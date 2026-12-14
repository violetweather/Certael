using System.Globalization;
using System.Text;
using Certael.Server.Agent;
using Certael.Server.Configuration;
using Npgsql;

namespace Certael.Persistence.Postgres;

public sealed record OperatorOverview(
    string TenantId, string EnvironmentId, DateTimeOffset GeneratedAt,
    long OpenCases, long InReviewCases, long CasesOpenedLast24Hours,
    long ActiveSessions, long ActiveAgentSessions, long FindingsLast24Hours,
    long EconomyFindingsLast24Hours, long RelationshipFindingsLast24Hours,
    long FailedAuditEventsLast24Hours, long OpenPlayerReports,
    long FailedNotificationsLast24Hours,
    IReadOnlyList<OperatorDailyCount> CasesOpenedByDay,
    IReadOnlyList<OperatorLabeledCount> FindingsBySignalFamily);

public sealed record OperatorDailyCount(DateTimeOffset Day, long Count);
public sealed record OperatorLabeledCount(string Label, long Count);

public sealed record OperatorPage<T>(IReadOnlyList<T> Items, string? NextCursor, bool HasMore);

public sealed record EconomyFindingView(
    Guid FindingId, string GameId, string EnvironmentId, string RuleId, string RuleVersion,
    string ProfileId, string ProfileVersion, string ProfileStage, int EventCount,
    string AuthoritativeFieldsJson, DateTimeOffset WindowStart, DateTimeOffset WindowEnd,
    string ReplayDigest, DateTimeOffset CreatedAt);

public sealed record RelationshipFindingView(
    Guid FindingId, string GameId, string EnvironmentId, string RuleId, string RuleVersion,
    string ProfileId, string ProfileVersion, string ProfileStage, int WindowDays,
    int EventCount, string BaselineVersion, string Threshold, string ReplayDigest,
    DateTimeOffset CreatedAt);

public sealed record RelationshipGraphEdge(
    string SourceSubject, string TargetSubject, string EdgeKind, long TotalWeight,
    long EventCount, DateTimeOffset LastObservedAt);

public sealed record RelationshipGraph(
    string GameId, string EnvironmentId, DateTimeOffset Since, string? FocusSubject,
    IReadOnlyList<RelationshipGraphEdge> Edges, bool Truncated);

public sealed record AgentPolicyListItem(
    string PolicyId, string GameId, string EnvironmentId,
    AgentRequirementMode RequirementMode, int HeartbeatSeconds, int ReportSeconds,
    int DisconnectGraceSeconds, string MinimumAgentVersion, DateTimeOffset ExpiresAt,
    AgentPolicyDeploymentStage Stage, int CanaryPercentage, int ApprovalCount,
    string Digest, DateTimeOffset CreatedAt, string CreatedBy, DateTimeOffset UpdatedAt,
    string UpdatedBy);

public sealed record AgentBuildListItem(
    string GameId, string EnvironmentId, string BuildId, DateTimeOffset RegisteredAt,
    string RegisteredBy, DateTimeOffset? RevokedAt, string? RevokedBy, bool HasSignedManifest);

public sealed record SignedConfigurationListItem(
    SignedConfigurationKind Kind, string ArtifactId, string Version, string GameId,
    string EnvironmentId, SignedConfigurationStage Stage, int CanaryPercentage,
    int ApprovalCount, string Digest, string SigningKeyId, bool Active,
    DateTimeOffset CreatedAt, string CreatedBy, DateTimeOffset UpdatedAt, string UpdatedBy);

public sealed record SessionListItem(
    string SessionId, string GameId, string EnvironmentId, string PlayerSubject,
    string MatchId, string AuthoritativeServerId, string BuildId, string SigningKeyId,
    string ProtectionProfileId, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt,
    DateTimeOffset? AbsoluteExpiresAt, DateTimeOffset? RevokedAt, string Status);

public sealed record SessionSearchQuery(
    string TenantId, string EnvironmentId, string? PlayerSubject = null,
    string? SessionId = null, string? MatchId = null, string? GameId = null,
    string? BuildId = null, bool ActiveOnly = false, string? Cursor = null,
    int PageSize = 50);

public sealed record AuditListItem(
    Guid AuditId, string OperatorSubject, string Operation, string ResourceType,
    string ResourceId, string Reason, string? BeforeDigest, string? AfterDigest,
    string RequestId, DateTimeOffset OccurredAt, bool Succeeded, string? SourceNetwork,
    string? WorkloadIdentity);

public sealed record AuditSearchQuery(
    string TenantId, string EnvironmentId, string? Operation = null,
    string? OperatorSubject = null, string? ResourceType = null, bool? Succeeded = null,
    string? Cursor = null, int PageSize = 50);

/// <summary>
/// Tenant-scoped read model for the operator console. Every query runs inside a
/// transaction that sets <c>certael.tenant_id</c>, so forced row-level security
/// still applies when the connection role is not the table owner.
/// </summary>
public sealed class PostgresOperatorReadStore(NpgsqlDataSource dataSource)
{
    public async ValueTask<OperatorOverview> OverviewAsync(string tenantId,
        string environmentId, CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, tenantId, cancellationToken);
        long[] counts = new long[11];
        await using (var command = new NpgsqlCommand("""
            SELECT
              (SELECT count(*) FROM certael_cases
                WHERE tenant_id=$1 AND environment_id=$2 AND state='Open' AND expires_at>now()),
              (SELECT count(*) FROM certael_cases
                WHERE tenant_id=$1 AND environment_id=$2 AND state='InReview' AND expires_at>now()),
              (SELECT count(*) FROM certael_cases
                WHERE tenant_id=$1 AND environment_id=$2 AND created_at>now()-interval '24 hours'),
              (SELECT count(*) FROM certael_sessions
                WHERE tenant_id=$1 AND environment_id=$2 AND revoked_at IS NULL AND expires_at>now()),
              (SELECT count(*) FROM certael_agent_sessions
                WHERE tenant_id=$1 AND environment_id=$2 AND revoked_at IS NULL AND expires_at>now()),
              (SELECT count(*) FROM certael_findings
                WHERE tenant_id=$1 AND environment_id=$2 AND observed_at>now()-interval '24 hours'),
              (SELECT count(*) FROM certael_economy_findings
                WHERE tenant_id=$1 AND environment_id=$2 AND created_at>now()-interval '24 hours'),
              (SELECT count(*) FROM certael_relationship_findings
                WHERE tenant_id=$1 AND environment_id=$2 AND created_at>now()-interval '24 hours'),
              (SELECT count(*) FROM certael_audit
                WHERE tenant_id=$1 AND environment_id=$2 AND NOT succeeded
                  AND occurred_at>now()-interval '24 hours'),
              (SELECT count(*) FROM certael_player_reports
                WHERE tenant_id=$1 AND environment_id=$2 AND state='Open' AND expires_at>now()),
              (SELECT count(*) FROM certael_notification_deliveries
                WHERE tenant_id=$1 AND state='Failed' AND created_at>now()-interval '24 hours')
            """, connection, transaction))
        {
            command.Parameters.AddWithValue(tenantId); command.Parameters.AddWithValue(environmentId);
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            for (int index = 0; index < counts.Length; index++) counts[index] = reader.GetInt64(index);
        }
        var byDay = new List<OperatorDailyCount>();
        await using (var command = new NpgsqlCommand("""
            SELECT date_trunc('day', created_at AT TIME ZONE 'UTC') AT TIME ZONE 'UTC', count(*)
            FROM certael_cases
            WHERE tenant_id=$1 AND environment_id=$2 AND created_at>now()-interval '14 days'
            GROUP BY 1 ORDER BY 1
            """, connection, transaction))
        {
            command.Parameters.AddWithValue(tenantId); command.Parameters.AddWithValue(environmentId);
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                byDay.Add(new(reader.GetFieldValue<DateTimeOffset>(0), reader.GetInt64(1)));
        }
        var bySignal = new List<OperatorLabeledCount>();
        await using (var command = new NpgsqlCommand("""
            SELECT signal_family, count(*)
            FROM certael_findings
            WHERE tenant_id=$1 AND environment_id=$2 AND observed_at>now()-interval '7 days'
            GROUP BY 1 ORDER BY 2 DESC, 1 LIMIT 16
            """, connection, transaction))
        {
            command.Parameters.AddWithValue(tenantId); command.Parameters.AddWithValue(environmentId);
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                bySignal.Add(new(reader.GetString(0), reader.GetInt64(1)));
        }
        await transaction.CommitAsync(cancellationToken);
        return new OperatorOverview(tenantId, environmentId, DateTimeOffset.UtcNow,
            counts[0], counts[1], counts[2], counts[3], counts[4], counts[5], counts[6],
            counts[7], counts[8], counts[9], counts[10], byDay, bySignal);
    }

    public async ValueTask<OperatorPage<EconomyFindingView>> EconomyFindingsAsync(
        string tenantId, string environmentId, string? gameId, string? ruleId,
        string? profileStage, string? cursor, int pageSize, CancellationToken cancellationToken)
    {
        (DateTimeOffset At, Guid Id)? after = OperatorCursor.Decode(cursor);
        int size = Math.Clamp(pageSize, 1, 250);
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, tenantId, cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT finding_id,game_id,environment_id,rule_id,rule_version,profile_id,
              profile_version,profile_stage,cardinality(event_ids),authoritative_fields::text,
              window_start,window_end,replay_digest,created_at
            FROM certael_economy_findings
            WHERE tenant_id=$1 AND environment_id=$2 AND expires_at>now()
              AND ($3::text IS NULL OR game_id=$3)
              AND ($4::text IS NULL OR rule_id=$4)
              AND ($5::text IS NULL OR profile_stage=$5)
              AND ($6::timestamptz IS NULL OR (created_at,finding_id) < ($6,$7))
            ORDER BY created_at DESC, finding_id DESC
            LIMIT $8
            """, connection, transaction);
        command.Parameters.AddWithValue(tenantId); command.Parameters.AddWithValue(environmentId);
        AddNullable(command, gameId); AddNullable(command, ruleId); AddNullable(command, profileStage);
        AddCursor(command, after); command.Parameters.AddWithValue(size + 1);
        var items = new List<EconomyFindingView>(size + 1);
        await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                items.Add(new EconomyFindingView(reader.GetGuid(0), reader.GetString(1),
                    reader.GetString(2), reader.GetString(3), reader.GetString(4),
                    reader.GetString(5), reader.GetString(6), reader.GetString(7),
                    reader.GetInt32(8), reader.GetString(9),
                    reader.GetFieldValue<DateTimeOffset>(10), reader.GetFieldValue<DateTimeOffset>(11),
                    Convert.ToHexString(reader.GetFieldValue<byte[]>(12)).ToLowerInvariant(),
                    reader.GetFieldValue<DateTimeOffset>(13)));
        }
        await transaction.CommitAsync(cancellationToken);
        return Page(items, size, item => (item.CreatedAt, item.FindingId));
    }

    public async ValueTask<OperatorPage<RelationshipFindingView>> RelationshipFindingsAsync(
        string tenantId, string environmentId, string? gameId, string? ruleId,
        string? cursor, int pageSize, CancellationToken cancellationToken)
    {
        (DateTimeOffset At, Guid Id)? after = OperatorCursor.Decode(cursor);
        int size = Math.Clamp(pageSize, 1, 250);
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, tenantId, cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT finding_id,game_id,environment_id,rule_id,rule_version,profile_id,
              profile_version,profile_stage,window_days,cardinality(event_ids),
              baseline_version,threshold,replay_digest,created_at
            FROM certael_relationship_findings
            WHERE tenant_id=$1 AND environment_id=$2 AND expires_at>now()
              AND ($3::text IS NULL OR game_id=$3)
              AND ($4::text IS NULL OR rule_id=$4)
              AND ($5::timestamptz IS NULL OR (created_at,finding_id) < ($5,$6))
            ORDER BY created_at DESC, finding_id DESC
            LIMIT $7
            """, connection, transaction);
        command.Parameters.AddWithValue(tenantId); command.Parameters.AddWithValue(environmentId);
        AddNullable(command, gameId); AddNullable(command, ruleId);
        AddCursor(command, after); command.Parameters.AddWithValue(size + 1);
        var items = new List<RelationshipFindingView>(size + 1);
        await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                items.Add(new RelationshipFindingView(reader.GetGuid(0), reader.GetString(1),
                    reader.GetString(2), reader.GetString(3), reader.GetString(4),
                    reader.GetString(5), reader.GetString(6), reader.GetString(7),
                    reader.GetInt32(8), reader.GetInt32(9), reader.GetString(10),
                    reader.GetString(11),
                    Convert.ToHexString(reader.GetFieldValue<byte[]>(12)).ToLowerInvariant(),
                    reader.GetFieldValue<DateTimeOffset>(13)));
        }
        await transaction.CommitAsync(cancellationToken);
        return Page(items, size, item => (item.CreatedAt, item.FindingId));
    }

    public async ValueTask<RelationshipGraph> RelationshipGraphAsync(string tenantId,
        string gameId, string environmentId, string? focusSubject, int days, int maximumEdges,
        CancellationToken cancellationToken)
    {
        int window = Math.Clamp(days, 1, 90);
        int maximum = Math.Clamp(maximumEdges, 1, 500);
        DateTimeOffset since = DateTimeOffset.UtcNow.AddDays(-window);
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, tenantId, cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT source_subject,target_subject,edge_kind,sum(weight)::bigint,count(*),max(occurred_at)
            FROM certael_relationship_edges
            WHERE tenant_id=$1 AND game_id=$2 AND environment_id=$3 AND occurred_at>$4
              AND ($5::text IS NULL OR source_subject=$5 OR target_subject=$5)
            GROUP BY source_subject,target_subject,edge_kind
            ORDER BY sum(weight) DESC, count(*) DESC, source_subject, target_subject, edge_kind
            LIMIT $6
            """, connection, transaction);
        command.Parameters.AddWithValue(tenantId); command.Parameters.AddWithValue(gameId);
        command.Parameters.AddWithValue(environmentId); command.Parameters.AddWithValue(since);
        AddNullable(command, focusSubject); command.Parameters.AddWithValue(maximum + 1);
        var edges = new List<RelationshipGraphEdge>(maximum + 1);
        await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                edges.Add(new RelationshipGraphEdge(reader.GetString(0), reader.GetString(1),
                    reader.GetString(2), reader.GetInt64(3), reader.GetInt64(4),
                    reader.GetFieldValue<DateTimeOffset>(5)));
        }
        await transaction.CommitAsync(cancellationToken);
        bool truncated = edges.Count > maximum;
        if (truncated) edges.RemoveAt(edges.Count - 1);
        return new RelationshipGraph(gameId, environmentId, since, focusSubject, edges, truncated);
    }

    public async ValueTask<IReadOnlyList<AgentPolicyListItem>> AgentPoliciesAsync(
        string tenantId, string environmentId, string? gameId,
        CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, tenantId, cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT p.policy_id,p.game_id,p.environment_id,p.requirement_mode,p.heartbeat_seconds,
              p.report_seconds,p.disconnect_grace_seconds,p.minimum_agent_version,p.expires_at,
              p.stage,p.canary_percentage,
              (SELECT count(*) FROM certael_agent_policy_approvals a
                WHERE a.tenant_id=p.tenant_id AND a.policy_id=p.policy_id
                  AND a.policy_digest=p.policy_digest)::integer,
              p.policy_digest,p.created_at,p.created_by,p.updated_at,p.updated_by
            FROM certael_agent_policies p
            WHERE p.tenant_id=$1 AND p.environment_id=$2 AND ($3::text IS NULL OR p.game_id=$3)
            ORDER BY p.updated_at DESC, p.policy_id
            LIMIT 500
            """, connection, transaction);
        command.Parameters.AddWithValue(tenantId); command.Parameters.AddWithValue(environmentId);
        AddNullable(command, gameId);
        var items = new List<AgentPolicyListItem>();
        await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                items.Add(new AgentPolicyListItem(reader.GetString(0), reader.GetString(1),
                    reader.GetString(2), (AgentRequirementMode)reader.GetInt32(3),
                    reader.GetInt32(4), reader.GetInt32(5), reader.GetInt32(6),
                    reader.GetString(7), reader.GetFieldValue<DateTimeOffset>(8),
                    (AgentPolicyDeploymentStage)reader.GetInt32(9), reader.GetInt32(10),
                    reader.GetInt32(11), Convert.ToHexString(reader.GetFieldValue<byte[]>(12)),
                    reader.GetFieldValue<DateTimeOffset>(13), reader.GetString(14),
                    reader.GetFieldValue<DateTimeOffset>(15), reader.GetString(16)));
        }
        await transaction.CommitAsync(cancellationToken);
        return items;
    }

    public async ValueTask<IReadOnlyList<AgentBuildListItem>> AgentBuildsAsync(
        string tenantId, string environmentId, string? gameId, bool includeRevoked,
        CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, tenantId, cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT game_id,environment_id,build_id,registered_at,registered_by,revoked_at,
              revoked_by,signed_build_manifest IS NOT NULL
            FROM certael_agent_builds
            WHERE tenant_id=$1 AND environment_id=$2 AND ($3::text IS NULL OR game_id=$3)
              AND ($4 OR revoked_at IS NULL)
            ORDER BY registered_at DESC, game_id, build_id
            LIMIT 1000
            """, connection, transaction);
        command.Parameters.AddWithValue(tenantId); command.Parameters.AddWithValue(environmentId);
        AddNullable(command, gameId); command.Parameters.AddWithValue(includeRevoked);
        var items = new List<AgentBuildListItem>();
        await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                items.Add(new AgentBuildListItem(reader.GetString(0), reader.GetString(1),
                    reader.GetString(2), reader.GetFieldValue<DateTimeOffset>(3),
                    reader.GetString(4),
                    reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5),
                    reader.IsDBNull(6) ? null : reader.GetString(6), reader.GetBoolean(7)));
        }
        await transaction.CommitAsync(cancellationToken);
        return items;
    }

    public async ValueTask<IReadOnlyList<SignedConfigurationListItem>> SignedConfigurationsAsync(
        string tenantId, string environmentId, SignedConfigurationKind? kind, string? gameId,
        CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, tenantId, cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT c.artifact_kind,c.artifact_id,c.version,c.game_id,c.environment_id,c.stage,
              c.canary_percentage,
              (SELECT count(*) FROM certael_signed_configuration_approvals a
                WHERE a.tenant_id=c.tenant_id AND a.artifact_kind=c.artifact_kind
                  AND a.artifact_id=c.artifact_id AND a.version=c.version
                  AND a.artifact_digest=c.digest)::integer,
              c.digest,c.signing_key_id,
              EXISTS(SELECT 1 FROM certael_signed_configuration_active x
                WHERE x.tenant_id=c.tenant_id AND x.artifact_kind=c.artifact_kind
                  AND x.game_id=c.game_id AND x.environment_id=c.environment_id
                  AND x.active_artifact_id=c.artifact_id AND x.active_version=c.version),
              c.created_at,c.created_by,c.updated_at,c.updated_by
            FROM certael_signed_configurations c
            WHERE c.tenant_id=$1 AND c.environment_id=$2
              AND ($3::integer IS NULL OR c.artifact_kind=$3)
              AND ($4::text IS NULL OR c.game_id=$4)
            ORDER BY c.updated_at DESC, c.artifact_id, c.version
            LIMIT 500
            """, connection, transaction);
        command.Parameters.AddWithValue(tenantId); command.Parameters.AddWithValue(environmentId);
        command.Parameters.Add(new NpgsqlParameter
        { Value = kind is null ? DBNull.Value : (object)(int)kind.Value,
          NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Integer });
        AddNullable(command, gameId);
        var items = new List<SignedConfigurationListItem>();
        await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                items.Add(new SignedConfigurationListItem(
                    (SignedConfigurationKind)reader.GetInt32(0), reader.GetString(1),
                    reader.GetString(2), reader.GetString(3), reader.GetString(4),
                    (SignedConfigurationStage)reader.GetInt32(5), reader.GetInt32(6),
                    reader.GetInt32(7), Convert.ToHexString(reader.GetFieldValue<byte[]>(8)),
                    reader.GetString(9), reader.GetBoolean(10),
                    reader.GetFieldValue<DateTimeOffset>(11), reader.GetString(12),
                    reader.GetFieldValue<DateTimeOffset>(13), reader.GetString(14)));
        }
        await transaction.CommitAsync(cancellationToken);
        return items;
    }

    public async ValueTask<OperatorPage<SessionListItem>> SessionsAsync(SessionSearchQuery query,
        CancellationToken cancellationToken)
    {
        (DateTimeOffset At, Guid Id)? after = OperatorCursor.Decode(query.Cursor, textId: true,
            out string? afterSession);
        int size = Math.Clamp(query.PageSize, 1, 250);
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, query.TenantId, cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT session_id,game_id,environment_id,player_subject,match_id,
              authoritative_server_id,build_id,signing_key_id,protection_profile_id,created_at,
              expires_at,absolute_expires_at,revoked_at
            FROM certael_sessions
            WHERE tenant_id=$1 AND environment_id=$2
              AND ($3::text IS NULL OR player_subject=$3)
              AND ($4::text IS NULL OR session_id=$4)
              AND ($5::text IS NULL OR match_id=$5)
              AND ($6::text IS NULL OR game_id=$6)
              AND ($7::text IS NULL OR build_id=$7)
              AND (NOT $8 OR (revoked_at IS NULL AND expires_at>now()))
              AND ($9::timestamptz IS NULL OR (created_at,session_id) < ($9,$10))
            ORDER BY created_at DESC, session_id DESC
            LIMIT $11
            """, connection, transaction);
        command.Parameters.AddWithValue(query.TenantId);
        command.Parameters.AddWithValue(query.EnvironmentId);
        AddNullable(command, query.PlayerSubject); AddNullable(command, query.SessionId);
        AddNullable(command, query.MatchId); AddNullable(command, query.GameId);
        AddNullable(command, query.BuildId); command.Parameters.AddWithValue(query.ActiveOnly);
        command.Parameters.Add(new NpgsqlParameter
        { Value = after is null ? DBNull.Value : after.Value.At,
          NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.TimestampTz });
        command.Parameters.Add(new NpgsqlParameter
        { Value = (object?)afterSession ?? DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text });
        command.Parameters.AddWithValue(size + 1);
        var items = new List<SessionListItem>(size + 1);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                DateTimeOffset expires = reader.GetFieldValue<DateTimeOffset>(10);
                DateTimeOffset? revoked = reader.IsDBNull(12) ? null
                    : reader.GetFieldValue<DateTimeOffset>(12);
                items.Add(new SessionListItem(reader.GetString(0), reader.GetString(1),
                    reader.GetString(2), reader.GetString(3), reader.GetString(4),
                    reader.GetString(5), reader.GetString(6), reader.GetString(7),
                    reader.GetString(8), reader.GetFieldValue<DateTimeOffset>(9), expires,
                    reader.IsDBNull(11) ? null : reader.GetFieldValue<DateTimeOffset>(11),
                    revoked, revoked is not null ? "Revoked" : expires <= now ? "Expired" : "Active"));
            }
        }
        await transaction.CommitAsync(cancellationToken);
        bool hasMore = items.Count > size;
        if (hasMore) items.RemoveAt(items.Count - 1);
        string? next = hasMore ? OperatorCursor.Encode(items[^1].CreatedAt, items[^1].SessionId) : null;
        return new OperatorPage<SessionListItem>(items, next, hasMore);
    }

    public async ValueTask<OperatorPage<AuditListItem>> AuditAsync(AuditSearchQuery query,
        CancellationToken cancellationToken)
    {
        (DateTimeOffset At, Guid Id)? after = OperatorCursor.Decode(query.Cursor);
        int size = Math.Clamp(query.PageSize, 1, 250);
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, query.TenantId, cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT audit_id,operator_subject,operation,resource_type,resource_id,reason,
              before_digest,after_digest,request_id,occurred_at,succeeded,source_network,
              workload_identity
            FROM certael_audit
            WHERE tenant_id=$1 AND environment_id=$2
              AND ($3::text IS NULL OR operation LIKE $3 || '%')
              AND ($4::text IS NULL OR operator_subject=$4)
              AND ($5::text IS NULL OR resource_type=$5)
              AND ($6::boolean IS NULL OR succeeded=$6)
              AND ($7::timestamptz IS NULL OR (occurred_at,audit_id) < ($7,$8))
            ORDER BY occurred_at DESC, audit_id DESC
            LIMIT $9
            """, connection, transaction);
        command.Parameters.AddWithValue(query.TenantId);
        command.Parameters.AddWithValue(query.EnvironmentId);
        AddNullable(command, query.Operation is null ? null : EscapeLike(query.Operation));
        AddNullable(command, query.OperatorSubject); AddNullable(command, query.ResourceType);
        command.Parameters.Add(new NpgsqlParameter
        { Value = query.Succeeded is null ? DBNull.Value : query.Succeeded.Value,
          NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Boolean });
        AddCursor(command, after); command.Parameters.AddWithValue(size + 1);
        var items = new List<AuditListItem>(size + 1);
        await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                items.Add(new AuditListItem(reader.GetGuid(0), reader.GetString(1),
                    reader.GetString(2), reader.GetString(3), reader.GetString(4),
                    reader.GetString(5), reader.IsDBNull(6) ? null : reader.GetString(6),
                    reader.IsDBNull(7) ? null : reader.GetString(7), reader.GetString(8),
                    reader.GetFieldValue<DateTimeOffset>(9), reader.GetBoolean(10),
                    reader.IsDBNull(11) ? null : reader.GetString(11),
                    reader.IsDBNull(12) ? null : reader.GetString(12)));
        }
        await transaction.CommitAsync(cancellationToken);
        return Page(items, size, item => (item.OccurredAt, item.AuditId));
    }

    private static OperatorPage<T> Page<T>(List<T> items, int size,
        Func<T, (DateTimeOffset At, Guid Id)> key)
    {
        bool hasMore = items.Count > size;
        if (hasMore) items.RemoveAt(items.Count - 1);
        string? next = null;
        if (hasMore)
        {
            (DateTimeOffset at, Guid id) = key(items[^1]);
            next = OperatorCursor.Encode(at, id.ToString("N"));
        }
        return new OperatorPage<T>(items, next, hasMore);
    }

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    private static void AddNullable(NpgsqlCommand command, string? value) =>
        command.Parameters.Add(new NpgsqlParameter
        { Value = (object?)value ?? DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text });

    private static void AddCursor(NpgsqlCommand command, (DateTimeOffset At, Guid Id)? after)
    {
        command.Parameters.Add(new NpgsqlParameter
        { Value = after is null ? DBNull.Value : after.Value.At,
          NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.TimestampTz });
        command.Parameters.Add(new NpgsqlParameter
        { Value = after is null ? DBNull.Value : after.Value.Id,
          NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Uuid });
    }

    private static async ValueTask SetTenantAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, string tenantId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT set_config('certael.tenant_id',$1,true)", connection, transaction);
        command.Parameters.AddWithValue(tenantId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}

/// <summary>Opaque keyset cursor: base64url("unixMicros|identifier").</summary>
public static class OperatorCursor
{
    public static string Encode(DateTimeOffset at, string identifier)
    {
        long micros = (at.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / 10;
        string text = string.Create(CultureInfo.InvariantCulture, $"{micros}|{identifier}");
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(text))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static (DateTimeOffset At, Guid Id)? Decode(string? cursor)
    {
        (DateTimeOffset At, Guid Id)? value = Decode(cursor, textId: false, out _);
        return value;
    }

    public static (DateTimeOffset At, Guid Id)? Decode(string? cursor, bool textId,
        out string? identifier)
    {
        identifier = null;
        if (string.IsNullOrEmpty(cursor)) return null;
        if (cursor.Length > 512) throw new ArgumentException("Cursor is invalid.");
        try
        {
            string padded = cursor.Replace('-', '+').Replace('_', '/');
            padded += new string('=', (4 - padded.Length % 4) % 4);
            string text = Encoding.UTF8.GetString(Convert.FromBase64String(padded));
            int separator = text.IndexOf('|', StringComparison.Ordinal);
            if (separator <= 0 || !long.TryParse(text.AsSpan(0, separator), NumberStyles.None,
                CultureInfo.InvariantCulture, out long micros))
                throw new ArgumentException("Cursor is invalid.");
            DateTimeOffset at = new(DateTimeOffset.UnixEpoch.UtcTicks + micros * 10, TimeSpan.Zero);
            string tail = text[(separator + 1)..];
            if (textId)
            {
                if (tail.Length is < 1 or > 128) throw new ArgumentException("Cursor is invalid.");
                identifier = tail;
                return (at, Guid.Empty);
            }
            return Guid.TryParseExact(tail, "N", out Guid id) ? (at, id)
                : throw new ArgumentException("Cursor is invalid.");
        }
        catch (FormatException)
        {
            throw new ArgumentException("Cursor is invalid.");
        }
    }
}
