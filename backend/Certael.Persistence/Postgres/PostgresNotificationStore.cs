using Npgsql;
using NpgsqlTypes;

namespace Certael.Persistence.Postgres;

public sealed record CaseActivityNotification(
    Guid ActivityId, Guid CaseId, string ActivityType, DateTimeOffset OccurredAt,
    string GameId, string EnvironmentId, string PlayerSubject, string CaseTitle,
    string CaseState, string Category, string SignedPolicyId, string SignedPolicyVersion,
    string? AssignedTo);

/// <summary>New activity after the stored cursor, plus the cursor the scan started from.</summary>
public sealed record NotificationScan(IReadOnlyList<CaseActivityNotification> Activity,
    DateTimeOffset StartAt, Guid StartId);

public sealed record PendingNotification(Guid DeliveryId, string EndpointName, string EventType,
    Guid SourceId, string PayloadJson, int Attempts);

public sealed record NotificationDelivery(Guid DeliveryId, string EndpointName, string EventType,
    Guid SourceId, string PayloadJson);

public sealed record NotificationDeliveryView(Guid DeliveryId, string EndpointName,
    string EventType, Guid SourceId, string State, int Attempts, DateTimeOffset NextAttemptAt,
    int? LastStatus, string? LastError, DateTimeOffset CreatedAt, DateTimeOffset? DeliveredAt);

/// <summary>
/// Durable cursor plus delivery outbox for outbound case notifications. A delivery
/// is unique per endpoint and source activity, so a crashed scan never sends twice.
/// </summary>
public sealed class PostgresNotificationStore(NpgsqlDataSource dataSource)
{
    public async ValueTask<NotificationScan> ScanCaseActivityAsync(string tenantId,
        string notifierName, int maximum, CancellationToken cancellationToken)
    {
        int size = Math.Clamp(maximum, 1, 1000);
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, tenantId, cancellationToken);
        DateTimeOffset cursorAt;
        Guid cursorId;
        await using (var cursor = new NpgsqlCommand("""
            INSERT INTO certael_notification_cursors(tenant_id,notifier_name,last_occurred_at,last_activity_id)
            VALUES($1,$2,now(),'00000000-0000-0000-0000-000000000000')
            ON CONFLICT (tenant_id,notifier_name) DO UPDATE SET tenant_id=EXCLUDED.tenant_id
            RETURNING last_occurred_at,last_activity_id
            """, connection, transaction))
        {
            cursor.Parameters.AddWithValue(tenantId); cursor.Parameters.AddWithValue(notifierName);
            await using NpgsqlDataReader reader = await cursor.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            cursorAt = reader.GetFieldValue<DateTimeOffset>(0);
            cursorId = reader.GetGuid(1);
        }
        var rows = new List<CaseActivityNotification>(size);
        await using (var command = new NpgsqlCommand("""
            SELECT a.activity_id,a.case_id,a.activity_type,a.occurred_at,c.game_id,c.environment_id,
              c.player_subject,c.title,c.state,
              COALESCE(c.category,'General'),c.signed_policy_id,c.signed_policy_version,c.assigned_to
            FROM certael_case_activity a
            JOIN certael_cases c ON c.tenant_id=a.tenant_id AND c.case_id=a.case_id
            WHERE a.tenant_id=$1 AND (a.occurred_at,a.activity_id) > ($2,$3)
              -- occurred_at is the writer's transaction start; trail by a few seconds so
              -- slow transactions commit before the cursor passes their timestamp.
              AND a.occurred_at < now() - interval '10 seconds'
            ORDER BY a.occurred_at, a.activity_id
            LIMIT $4
            """, connection, transaction))
        {
            command.Parameters.AddWithValue(tenantId); command.Parameters.AddWithValue(cursorAt);
            command.Parameters.AddWithValue(cursorId); command.Parameters.AddWithValue(size);
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                rows.Add(new CaseActivityNotification(reader.GetGuid(0), reader.GetGuid(1),
                    reader.GetString(2), reader.GetFieldValue<DateTimeOffset>(3),
                    reader.GetString(4), reader.GetString(5), reader.GetString(6),
                    reader.GetString(7), reader.GetString(8), reader.GetString(9),
                    reader.GetString(10), reader.GetString(11),
                    reader.IsDBNull(12) ? null : reader.GetString(12)));
        }
        await transaction.CommitAsync(cancellationToken);
        return new NotificationScan(rows, cursorAt, cursorId);
    }

    /// <summary>
    /// Inserts deliveries and advances the cursor in one transaction. The cursor only
    /// moves forward when it still equals <paramref name="expectedAt"/>/<paramref name="expectedId"/>.
    /// </summary>
    public async ValueTask<bool> EnqueueAsync(string tenantId, string notifierName,
        DateTimeOffset expectedAt, Guid expectedId, DateTimeOffset nextAt, Guid nextId,
        IReadOnlyList<NotificationDelivery> deliveries, TimeSpan retention,
        CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, tenantId, cancellationToken);
        await using (var advance = new NpgsqlCommand("""
            UPDATE certael_notification_cursors
            SET last_occurred_at=$5, last_activity_id=$6, updated_at=now()
            WHERE tenant_id=$1 AND notifier_name=$2 AND last_occurred_at=$3 AND last_activity_id=$4
            """, connection, transaction))
        {
            advance.Parameters.AddWithValue(tenantId); advance.Parameters.AddWithValue(notifierName);
            advance.Parameters.AddWithValue(expectedAt); advance.Parameters.AddWithValue(expectedId);
            advance.Parameters.AddWithValue(nextAt); advance.Parameters.AddWithValue(nextId);
            if (await advance.ExecuteNonQueryAsync(cancellationToken) != 1)
            {
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }
        }
        DateTimeOffset expires = DateTimeOffset.UtcNow + retention;
        foreach (NotificationDelivery delivery in deliveries)
        {
            await using var insert = new NpgsqlCommand("""
                INSERT INTO certael_notification_deliveries(tenant_id,delivery_id,endpoint_name,
                  event_type,source_id,payload,expires_at)
                VALUES($1,$2,$3,$4,$5,$6,$7)
                ON CONFLICT (tenant_id,endpoint_name,source_id) DO NOTHING
                """, connection, transaction);
            insert.Parameters.AddWithValue(tenantId); insert.Parameters.AddWithValue(delivery.DeliveryId);
            insert.Parameters.AddWithValue(delivery.EndpointName);
            insert.Parameters.AddWithValue(delivery.EventType);
            insert.Parameters.AddWithValue(delivery.SourceId);
            insert.Parameters.AddWithValue(NpgsqlDbType.Jsonb, delivery.PayloadJson);
            insert.Parameters.AddWithValue(expires);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async ValueTask<IReadOnlyList<PendingNotification>> ClaimDueAsync(string tenantId,
        int maximum, TimeSpan lease, CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, tenantId, cancellationToken);
        await using var command = new NpgsqlCommand("""
            UPDATE certael_notification_deliveries d
            SET lease_until=now()+$3
            WHERE d.tenant_id=$1 AND d.delivery_id IN (
              SELECT delivery_id FROM certael_notification_deliveries
              WHERE tenant_id=$1 AND state='Pending' AND next_attempt_at<=now()
                AND (lease_until IS NULL OR lease_until<now()) AND expires_at>now()
              ORDER BY next_attempt_at
              LIMIT $2
              FOR UPDATE SKIP LOCKED)
            RETURNING d.delivery_id,d.endpoint_name,d.event_type,d.source_id,d.payload::text,d.attempts
            """, connection, transaction);
        command.Parameters.AddWithValue(tenantId);
        command.Parameters.AddWithValue(Math.Clamp(maximum, 1, 500));
        command.Parameters.AddWithValue(lease);
        var claimed = new List<PendingNotification>();
        await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                claimed.Add(new PendingNotification(reader.GetGuid(0), reader.GetString(1),
                    reader.GetString(2), reader.GetGuid(3), reader.GetString(4), reader.GetInt32(5)));
        }
        await transaction.CommitAsync(cancellationToken);
        return claimed;
    }

    public async ValueTask RecordAttemptAsync(string tenantId, Guid deliveryId, bool delivered,
        bool terminal, int? status, string? error, DateTimeOffset nextAttemptAt,
        CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, tenantId, cancellationToken);
        await using var command = new NpgsqlCommand("""
            UPDATE certael_notification_deliveries
            SET attempts=LEAST(attempts+1,100), lease_until=NULL, last_status=$3, last_error=$4,
              state=CASE WHEN $5 THEN 'Delivered' WHEN $6 THEN 'Failed' ELSE 'Pending' END,
              delivered_at=CASE WHEN $5 THEN now() ELSE NULL END,
              next_attempt_at=$7
            WHERE tenant_id=$1 AND delivery_id=$2
            """, connection, transaction);
        command.Parameters.AddWithValue(tenantId); command.Parameters.AddWithValue(deliveryId);
        command.Parameters.Add(new NpgsqlParameter
        { Value = status is null ? DBNull.Value : status.Value, NpgsqlDbType = NpgsqlDbType.Integer });
        command.Parameters.Add(new NpgsqlParameter
        { Value = error is null ? DBNull.Value : error[..Math.Min(error.Length, 512)],
          NpgsqlDbType = NpgsqlDbType.Text });
        command.Parameters.AddWithValue(delivered); command.Parameters.AddWithValue(terminal);
        command.Parameters.AddWithValue(nextAttemptAt);
        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async ValueTask<IReadOnlyList<NotificationDeliveryView>> RecentAsync(string tenantId,
        int maximum, CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, tenantId, cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT delivery_id,endpoint_name,event_type,source_id,state,attempts,next_attempt_at,
              last_status,last_error,created_at,delivered_at
            FROM certael_notification_deliveries
            WHERE tenant_id=$1
            ORDER BY created_at DESC, delivery_id DESC
            LIMIT $2
            """, connection, transaction);
        command.Parameters.AddWithValue(tenantId);
        command.Parameters.AddWithValue(Math.Clamp(maximum, 1, 500));
        var items = new List<NotificationDeliveryView>();
        await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                items.Add(new NotificationDeliveryView(reader.GetGuid(0), reader.GetString(1),
                    reader.GetString(2), reader.GetGuid(3), reader.GetString(4), reader.GetInt32(5),
                    reader.GetFieldValue<DateTimeOffset>(6),
                    reader.IsDBNull(7) ? null : reader.GetInt32(7),
                    reader.IsDBNull(8) ? null : reader.GetString(8),
                    reader.GetFieldValue<DateTimeOffset>(9),
                    reader.IsDBNull(10) ? null : reader.GetFieldValue<DateTimeOffset>(10)));
        }
        await transaction.CommitAsync(cancellationToken);
        return items;
    }

    public async ValueTask<int> PurgeExpiredAsync(string tenantId,
        CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, tenantId, cancellationToken);
        await using var command = new NpgsqlCommand(
            "DELETE FROM certael_notification_deliveries WHERE tenant_id=$1 AND expires_at<=now()",
            connection, transaction);
        command.Parameters.AddWithValue(tenantId);
        int deleted = await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return deleted;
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
