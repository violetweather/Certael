using System.Security.Cryptography;
using System.Text;
using Npgsql;
using NpgsqlTypes;

namespace Certael.Persistence.Postgres;

public enum PlayerReportState { Open, Escalated, Dismissed }

public sealed record PlayerReportSubmission(
    string TenantId, string GameId, string EnvironmentId, string ReportedSubject,
    string ReporterSubject, string? MatchId, string Category, string? Description,
    string SubmittedBy);

public sealed record PlayerReport(
    Guid ReportId, string GameId, string EnvironmentId, string ReportedSubject,
    string ReporterDigest, string? MatchId, string Category, string? Description,
    string SubmittedBy, PlayerReportState State, Guid? LinkedCaseId, string? TriagedBy,
    string? TriageReason, DateTimeOffset? TriagedAt, DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt);

public sealed record PlayerReportSubmissionResult(PlayerReport Report, bool Duplicate,
    int DistinctReportersInWindow, IReadOnlyList<PlayerReport> OpenReportsInWindow);

public sealed record PlayerReportQuery(
    string TenantId, string EnvironmentId, PlayerReportState? State = null,
    string? GameId = null, string? ReportedSubject = null, string? Category = null,
    string? Cursor = null, int PageSize = 50);

public sealed class PlayerReportException(string message) : Exception(message);

/// <summary>
/// Stores player-submitted reports relayed by an authenticated game server.
/// Reporter identities are kept only as a domain-separated SHA-256 digest so
/// operators can count distinct reporters without reading who reported whom.
/// </summary>
public sealed class PostgresPlayerReportStore(NpgsqlDataSource dataSource,
    TimeSpan? retention = null)
{
    private readonly TimeSpan _retention = retention ?? TimeSpan.FromDays(30);

    public static byte[] ReporterDigest(string tenantId, string reporterSubject) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(
            $"certael.player-report.reporter.v1\0{tenantId}\0{reporterSubject}"));

    public async ValueTask<PlayerReportSubmissionResult> SubmitAsync(
        PlayerReportSubmission submission, TimeSpan escalationWindow,
        CancellationToken cancellationToken)
    {
        Validate(submission);
        if (_retention <= TimeSpan.Zero || _retention > TimeSpan.FromDays(180))
            throw new InvalidOperationException("Player report retention must be between one tick and 180 days.");
        if (escalationWindow <= TimeSpan.Zero || escalationWindow > _retention)
            throw new ArgumentOutOfRangeException(nameof(escalationWindow));
        byte[] reporter = ReporterDigest(submission.TenantId, submission.ReporterSubject);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, submission.TenantId, cancellationToken);
        PlayerReport? inserted = null;
        await using (var command = new NpgsqlCommand("""
            INSERT INTO certael_player_reports(tenant_id,report_id,game_id,environment_id,
              reported_subject,reporter_digest,match_id,category,description,submitted_by,expires_at)
            VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11)
            ON CONFLICT DO NOTHING
            RETURNING report_id,game_id,environment_id,reported_subject,reporter_digest,match_id,
              category,description,submitted_by,state,linked_case_id,triaged_by,triage_reason,
              triaged_at,created_at,expires_at
            """, connection, transaction))
        {
            command.Parameters.AddWithValue(submission.TenantId);
            command.Parameters.AddWithValue(Guid.CreateVersion7(now));
            command.Parameters.AddWithValue(submission.GameId);
            command.Parameters.AddWithValue(submission.EnvironmentId);
            command.Parameters.AddWithValue(submission.ReportedSubject);
            command.Parameters.AddWithValue(reporter);
            AddNullable(command, submission.MatchId);
            command.Parameters.AddWithValue(submission.Category);
            AddNullable(command, submission.Description);
            command.Parameters.AddWithValue(submission.SubmittedBy);
            command.Parameters.AddWithValue(now + _retention);
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken)) inserted = Read(reader);
        }
        bool duplicate = inserted is null;
        PlayerReport report = inserted ?? await FindExistingAsync(connection, transaction,
            submission, reporter, cancellationToken)
            ?? throw new PlayerReportException("The report conflicted but could not be found.");
        int distinct;
        await using (var count = new NpgsqlCommand("""
            SELECT count(DISTINCT reporter_digest)::integer
            FROM certael_player_reports
            WHERE tenant_id=$1 AND game_id=$2 AND environment_id=$3 AND reported_subject=$4
              AND created_at>$5 AND state<>'Dismissed' AND expires_at>now()
            """, connection, transaction))
        {
            count.Parameters.AddWithValue(submission.TenantId);
            count.Parameters.AddWithValue(submission.GameId);
            count.Parameters.AddWithValue(submission.EnvironmentId);
            count.Parameters.AddWithValue(submission.ReportedSubject);
            count.Parameters.AddWithValue(now - escalationWindow);
            distinct = (int)(await count.ExecuteScalarAsync(cancellationToken))!;
        }
        var open = new List<PlayerReport>();
        await using (var list = new NpgsqlCommand("""
            SELECT report_id,game_id,environment_id,reported_subject,reporter_digest,match_id,
              category,description,submitted_by,state,linked_case_id,triaged_by,triage_reason,
              triaged_at,created_at,expires_at
            FROM certael_player_reports
            WHERE tenant_id=$1 AND game_id=$2 AND environment_id=$3 AND reported_subject=$4
              AND created_at>$5 AND state='Open' AND expires_at>now()
            ORDER BY created_at, report_id
            LIMIT 200
            """, connection, transaction))
        {
            list.Parameters.AddWithValue(submission.TenantId);
            list.Parameters.AddWithValue(submission.GameId);
            list.Parameters.AddWithValue(submission.EnvironmentId);
            list.Parameters.AddWithValue(submission.ReportedSubject);
            list.Parameters.AddWithValue(now - escalationWindow);
            await using NpgsqlDataReader reader = await list.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) open.Add(Read(reader));
        }
        await transaction.CommitAsync(cancellationToken);
        return new PlayerReportSubmissionResult(report, duplicate, distinct, open);
    }

    public async ValueTask<OperatorPage<PlayerReport>> SearchAsync(PlayerReportQuery query,
        CancellationToken cancellationToken)
    {
        (DateTimeOffset At, Guid Id)? after = OperatorCursor.Decode(query.Cursor);
        int size = Math.Clamp(query.PageSize, 1, 250);
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, query.TenantId, cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT report_id,game_id,environment_id,reported_subject,reporter_digest,match_id,
              category,description,submitted_by,state,linked_case_id,triaged_by,triage_reason,
              triaged_at,created_at,expires_at
            FROM certael_player_reports
            WHERE tenant_id=$1 AND environment_id=$2 AND expires_at>now()
              AND ($3::text IS NULL OR state=$3)
              AND ($4::text IS NULL OR game_id=$4)
              AND ($5::text IS NULL OR reported_subject=$5)
              AND ($6::text IS NULL OR category=$6)
              AND ($7::timestamptz IS NULL OR (created_at,report_id) < ($7,$8))
            ORDER BY created_at DESC, report_id DESC
            LIMIT $9
            """, connection, transaction);
        command.Parameters.AddWithValue(query.TenantId);
        command.Parameters.AddWithValue(query.EnvironmentId);
        AddNullable(command, query.State?.ToString()); AddNullable(command, query.GameId);
        AddNullable(command, query.ReportedSubject); AddNullable(command, query.Category);
        command.Parameters.Add(new NpgsqlParameter
        { Value = after is null ? DBNull.Value : after.Value.At, NpgsqlDbType = NpgsqlDbType.TimestampTz });
        command.Parameters.Add(new NpgsqlParameter
        { Value = after is null ? DBNull.Value : after.Value.Id, NpgsqlDbType = NpgsqlDbType.Uuid });
        command.Parameters.AddWithValue(size + 1);
        var items = new List<PlayerReport>(size + 1);
        await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken)) items.Add(Read(reader));
        }
        await transaction.CommitAsync(cancellationToken);
        bool hasMore = items.Count > size;
        if (hasMore) items.RemoveAt(items.Count - 1);
        string? next = hasMore
            ? OperatorCursor.Encode(items[^1].CreatedAt, items[^1].ReportId.ToString("N")) : null;
        return new OperatorPage<PlayerReport>(items, next, hasMore);
    }

    public async ValueTask<PlayerReport?> TriageAsync(string tenantId, string environmentId,
        Guid reportId, PlayerReportState target, Guid? linkedCaseId, string actor, string reason,
        CancellationToken cancellationToken)
    {
        if (target == PlayerReportState.Open || !Enum.IsDefined(target))
            throw new PlayerReportException("Reports can only move from Open to Escalated or Dismissed.");
        if (string.IsNullOrWhiteSpace(actor) || actor.Length > 128
            || string.IsNullOrWhiteSpace(reason) || reason.Length > 512 || reason.Any(char.IsControl))
            throw new PlayerReportException("Triage input is invalid.");
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, tenantId, cancellationToken);
        PlayerReport? result = null;
        await using (var command = new NpgsqlCommand("""
            UPDATE certael_player_reports
            SET state=$4, linked_case_id=$5, triaged_by=$6, triage_reason=$7, triaged_at=now()
            WHERE tenant_id=$1 AND environment_id=$2 AND report_id=$3 AND state='Open'
            RETURNING report_id,game_id,environment_id,reported_subject,reporter_digest,match_id,
              category,description,submitted_by,state,linked_case_id,triaged_by,triage_reason,
              triaged_at,created_at,expires_at
            """, connection, transaction))
        {
            command.Parameters.AddWithValue(tenantId); command.Parameters.AddWithValue(environmentId);
            command.Parameters.AddWithValue(reportId); command.Parameters.AddWithValue(target.ToString());
            command.Parameters.Add(new NpgsqlParameter
            { Value = linkedCaseId is null ? DBNull.Value : linkedCaseId.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
            command.Parameters.AddWithValue(actor); command.Parameters.AddWithValue(reason);
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken)) result = Read(reader);
        }
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    /// <summary>Marks every open report in <paramref name="reportIds"/> as escalated to one case.</summary>
    public async ValueTask<int> EscalateAsync(string tenantId, IReadOnlyCollection<Guid> reportIds,
        Guid caseId, string actor, string reason, CancellationToken cancellationToken)
    {
        if (reportIds.Count == 0) return 0;
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, tenantId, cancellationToken);
        await using var command = new NpgsqlCommand("""
            UPDATE certael_player_reports
            SET state='Escalated', linked_case_id=$3, triaged_by=$4, triage_reason=$5, triaged_at=now()
            WHERE tenant_id=$1 AND report_id = ANY($2) AND state='Open'
            """, connection, transaction);
        command.Parameters.AddWithValue(tenantId); command.Parameters.AddWithValue(reportIds.ToArray());
        command.Parameters.AddWithValue(caseId); command.Parameters.AddWithValue(actor);
        command.Parameters.AddWithValue(reason);
        int updated = await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return updated;
    }

    /// <summary>Removes reports about the player and reports the player submitted.</summary>
    public async ValueTask<int> DeletePlayerAsync(string tenantId, string environmentId,
        string playerSubject, CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, tenantId, cancellationToken);
        await using var command = new NpgsqlCommand("""
            DELETE FROM certael_player_reports
            WHERE tenant_id=$1 AND environment_id=$2
              AND (reported_subject=$3 OR reporter_digest=$4)
            """, connection, transaction);
        command.Parameters.AddWithValue(tenantId); command.Parameters.AddWithValue(environmentId);
        command.Parameters.AddWithValue(playerSubject);
        command.Parameters.AddWithValue(ReporterDigest(tenantId, playerSubject));
        int deleted = await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return deleted;
    }

    public async ValueTask<int> PurgeExpiredAsync(string tenantId, CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, tenantId, cancellationToken);
        await using var command = new NpgsqlCommand(
            "DELETE FROM certael_player_reports WHERE tenant_id=$1 AND expires_at<=now()",
            connection, transaction);
        command.Parameters.AddWithValue(tenantId);
        int deleted = await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return deleted;
    }

    private static async ValueTask<PlayerReport?> FindExistingAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, PlayerReportSubmission submission, byte[] reporter,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
            SELECT report_id,game_id,environment_id,reported_subject,reporter_digest,match_id,
              category,description,submitted_by,state,linked_case_id,triaged_by,triage_reason,
              triaged_at,created_at,expires_at
            FROM certael_player_reports
            WHERE tenant_id=$1 AND game_id=$2 AND environment_id=$3 AND reported_subject=$4
              AND reporter_digest=$5 AND COALESCE(match_id,'')=COALESCE($6,'')
            LIMIT 1
            """, connection, transaction);
        command.Parameters.AddWithValue(submission.TenantId);
        command.Parameters.AddWithValue(submission.GameId);
        command.Parameters.AddWithValue(submission.EnvironmentId);
        command.Parameters.AddWithValue(submission.ReportedSubject);
        command.Parameters.AddWithValue(reporter);
        AddNullable(command, submission.MatchId);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Read(reader) : null;
    }

    private static PlayerReport Read(NpgsqlDataReader reader) => new(
        reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
        Convert.ToHexString(reader.GetFieldValue<byte[]>(4)).ToLowerInvariant(),
        reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetString(6),
        reader.IsDBNull(7) ? null : reader.GetString(7), reader.GetString(8),
        Enum.Parse<PlayerReportState>(reader.GetString(9)),
        reader.IsDBNull(10) ? null : reader.GetGuid(10),
        reader.IsDBNull(11) ? null : reader.GetString(11),
        reader.IsDBNull(12) ? null : reader.GetString(12),
        reader.IsDBNull(13) ? null : reader.GetFieldValue<DateTimeOffset>(13),
        reader.GetFieldValue<DateTimeOffset>(14), reader.GetFieldValue<DateTimeOffset>(15));

    private static void Validate(PlayerReportSubmission value)
    {
        if (!Identifier(value.TenantId, 128, colon: false) || !Identifier(value.GameId, 128, colon: false)
            || !Identifier(value.EnvironmentId, 128, colon: false)
            || !Identifier(value.ReportedSubject, 128, colon: true)
            || !Identifier(value.ReporterSubject, 128, colon: true)
            || (value.MatchId is not null && !Identifier(value.MatchId, 128, colon: true))
            || !Identifier(value.Category, 64, colon: false)
            || string.IsNullOrWhiteSpace(value.SubmittedBy) || value.SubmittedBy.Length > 128
            || (value.Description is not null && (value.Description.Length is < 1 or > 2000
                || value.Description.Any(character => char.IsControl(character)
                    && character is not ('\n' or '\t')))))
            throw new PlayerReportException("Player report input is invalid.");
        if (string.Equals(value.ReportedSubject, value.ReporterSubject, StringComparison.Ordinal))
            throw new PlayerReportException("Players cannot report themselves.");
    }

    private static bool Identifier(string value, int maximum, bool colon) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maximum && value.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-'
            || (colon && character == ':'));

    private static void AddNullable(NpgsqlCommand command, string? value) =>
        command.Parameters.Add(new NpgsqlParameter
        { Value = (object?)value ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });

    private static async ValueTask SetTenantAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, string tenantId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT set_config('certael.tenant_id',$1,true)", connection, transaction);
        command.Parameters.AddWithValue(tenantId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
