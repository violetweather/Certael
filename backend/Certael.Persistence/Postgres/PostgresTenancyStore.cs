using Npgsql;

namespace Certael.Persistence.Postgres;

public enum EnvironmentTier { Development, Staging, Production }

public sealed record TenantRecord(string TenantId, string? DisplayName, bool Enabled,
    bool EventProcessingEnabled, bool AnalyticsProcessingEnabled, DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt, string? UpdatedBy);

public sealed record GameRecord(string GameId, string DisplayName, bool Enabled, long Version,
    DateTimeOffset CreatedAt, string CreatedBy, DateTimeOffset UpdatedAt, string UpdatedBy);

public sealed record EnvironmentRecord(string EnvironmentId, string DisplayName,
    EnvironmentTier Tier, bool Enabled, long Version, DateTimeOffset CreatedAt,
    string CreatedBy, DateTimeOffset UpdatedAt, string UpdatedBy);

public sealed record GameEnvironmentRecord(string GameId, string EnvironmentId, bool Enabled,
    long Version, DateTimeOffset UpdatedAt, string UpdatedBy);

public sealed record TenancySnapshot(TenantRecord? Tenant, IReadOnlyList<GameRecord> Games,
    IReadOnlyList<EnvironmentRecord> Environments,
    IReadOnlyList<GameEnvironmentRecord> Bindings);

public sealed class TenancyException(string message) : Exception(message);

/// <summary>
/// Durable registry of tenants, games, environments, and which games may run in
/// which environments. Writes use optimistic versions; a zero expected version
/// means "create".
/// </summary>
public sealed class PostgresTenancyStore(NpgsqlDataSource dataSource)
{
    public async ValueTask<IReadOnlyList<TenantRecord>> ListTenantsAsync(
        CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT tenant_id,display_name,enabled,event_processing_enabled,
              analytics_processing_enabled,created_at,updated_at,updated_by
            FROM certael_tenant_catalog ORDER BY tenant_id LIMIT 10000
            """, connection);
        var results = new List<TenantRecord>();
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) results.Add(ReadTenant(reader));
        return results;
    }

    public async ValueTask<TenantRecord> UpsertTenantAsync(string tenantId, string? displayName,
        bool enabled, bool eventProcessing, bool analyticsProcessing, string actor,
        CancellationToken cancellationToken)
    {
        Validate(tenantId); ValidateDisplay(displayName, optional: true); ValidateActor(actor);
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            INSERT INTO certael_tenant_catalog(tenant_id,display_name,enabled,
              event_processing_enabled,analytics_processing_enabled,updated_by)
            VALUES($1,$2,$3,$4,$5,$6)
            ON CONFLICT (tenant_id) DO UPDATE SET display_name=EXCLUDED.display_name,
              enabled=EXCLUDED.enabled,
              event_processing_enabled=EXCLUDED.event_processing_enabled,
              analytics_processing_enabled=EXCLUDED.analytics_processing_enabled,
              updated_at=now(), updated_by=EXCLUDED.updated_by
            RETURNING tenant_id,display_name,enabled,event_processing_enabled,
              analytics_processing_enabled,created_at,updated_at,updated_by
            """, connection);
        command.Parameters.AddWithValue(tenantId);
        command.Parameters.Add(new NpgsqlParameter
        { Value = (object?)displayName ?? DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text });
        command.Parameters.AddWithValue(enabled); command.Parameters.AddWithValue(eventProcessing);
        command.Parameters.AddWithValue(analyticsProcessing); command.Parameters.AddWithValue(actor);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return ReadTenant(reader);
    }

    public async ValueTask<TenancySnapshot> SnapshotAsync(string tenantId,
        CancellationToken cancellationToken)
    {
        Validate(tenantId);
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, tenantId, cancellationToken);
        TenantRecord? tenant = null;
        await using (var command = new NpgsqlCommand("""
            SELECT tenant_id,display_name,enabled,event_processing_enabled,
              analytics_processing_enabled,created_at,updated_at,updated_by
            FROM certael_tenant_catalog WHERE tenant_id=$1
            """, connection, transaction))
        {
            command.Parameters.AddWithValue(tenantId);
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken)) tenant = ReadTenant(reader);
        }
        var games = new List<GameRecord>();
        await using (var command = new NpgsqlCommand("""
            SELECT game_id,display_name,enabled,version,created_at,created_by,updated_at,updated_by
            FROM certael_tenant_games WHERE tenant_id=$1 ORDER BY game_id
            """, connection, transaction))
        {
            command.Parameters.AddWithValue(tenantId);
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) games.Add(ReadGame(reader));
        }
        var environments = new List<EnvironmentRecord>();
        await using (var command = new NpgsqlCommand("""
            SELECT environment_id,display_name,tier,enabled,version,created_at,created_by,
              updated_at,updated_by
            FROM certael_tenant_environments WHERE tenant_id=$1 ORDER BY environment_id
            """, connection, transaction))
        {
            command.Parameters.AddWithValue(tenantId);
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) environments.Add(ReadEnvironment(reader));
        }
        var bindings = new List<GameEnvironmentRecord>();
        await using (var command = new NpgsqlCommand("""
            SELECT game_id,environment_id,enabled,version,updated_at,updated_by
            FROM certael_game_environments WHERE tenant_id=$1 ORDER BY game_id,environment_id
            """, connection, transaction))
        {
            command.Parameters.AddWithValue(tenantId);
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) bindings.Add(ReadBinding(reader));
        }
        await transaction.CommitAsync(cancellationToken);
        return new TenancySnapshot(tenant, games, environments, bindings);
    }

    public async ValueTask<GameRecord?> UpsertGameAsync(string tenantId, string gameId,
        string displayName, bool enabled, long expectedVersion, string actor,
        CancellationToken cancellationToken)
    {
        Validate(tenantId); Validate(gameId); ValidateDisplay(displayName, optional: false);
        ValidateActor(actor);
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, tenantId, cancellationToken);
        await RequireTenantAsync(connection, transaction, tenantId, cancellationToken);
        string sql = expectedVersion == 0 ? """
            INSERT INTO certael_tenant_games(tenant_id,game_id,display_name,enabled,created_by,updated_by)
            VALUES($1,$2,$3,$4,$5,$5)
            ON CONFLICT (tenant_id,game_id) DO NOTHING
            RETURNING game_id,display_name,enabled,version,created_at,created_by,updated_at,updated_by
            """ : """
            UPDATE certael_tenant_games SET display_name=$3, enabled=$4, updated_by=$5,
              updated_at=now(), version=version+1
            WHERE tenant_id=$1 AND game_id=$2 AND version=$6
            RETURNING game_id,display_name,enabled,version,created_at,created_by,updated_at,updated_by
            """;
        GameRecord? result = null;
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            command.Parameters.AddWithValue(tenantId); command.Parameters.AddWithValue(gameId);
            command.Parameters.AddWithValue(displayName); command.Parameters.AddWithValue(enabled);
            command.Parameters.AddWithValue(actor);
            if (expectedVersion != 0) command.Parameters.AddWithValue(expectedVersion);
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken)) result = ReadGame(reader);
        }
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async ValueTask<EnvironmentRecord?> UpsertEnvironmentAsync(string tenantId,
        string environmentId, string displayName, EnvironmentTier tier, bool enabled,
        long expectedVersion, string actor, CancellationToken cancellationToken)
    {
        Validate(tenantId); Validate(environmentId); ValidateDisplay(displayName, optional: false);
        ValidateActor(actor);
        if (!Enum.IsDefined(tier)) throw new TenancyException("Environment tier is invalid.");
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, tenantId, cancellationToken);
        await RequireTenantAsync(connection, transaction, tenantId, cancellationToken);
        string sql = expectedVersion == 0 ? """
            INSERT INTO certael_tenant_environments(tenant_id,environment_id,display_name,tier,
              enabled,created_by,updated_by)
            VALUES($1,$2,$3,$4,$5,$6,$6)
            ON CONFLICT (tenant_id,environment_id) DO NOTHING
            RETURNING environment_id,display_name,tier,enabled,version,created_at,created_by,
              updated_at,updated_by
            """ : """
            UPDATE certael_tenant_environments SET display_name=$3, tier=$4, enabled=$5,
              updated_by=$6, updated_at=now(), version=version+1
            WHERE tenant_id=$1 AND environment_id=$2 AND version=$7
            RETURNING environment_id,display_name,tier,enabled,version,created_at,created_by,
              updated_at,updated_by
            """;
        EnvironmentRecord? result = null;
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            command.Parameters.AddWithValue(tenantId); command.Parameters.AddWithValue(environmentId);
            command.Parameters.AddWithValue(displayName); command.Parameters.AddWithValue(tier.ToString());
            command.Parameters.AddWithValue(enabled); command.Parameters.AddWithValue(actor);
            if (expectedVersion != 0) command.Parameters.AddWithValue(expectedVersion);
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken)) result = ReadEnvironment(reader);
        }
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async ValueTask<GameEnvironmentRecord?> SetBindingAsync(string tenantId,
        string gameId, string environmentId, bool enabled, long expectedVersion, string actor,
        CancellationToken cancellationToken)
    {
        Validate(tenantId); Validate(gameId); Validate(environmentId); ValidateActor(actor);
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, tenantId, cancellationToken);
        string sql = expectedVersion == 0 ? """
            INSERT INTO certael_game_environments(tenant_id,game_id,environment_id,enabled,updated_by)
            VALUES($1,$2,$3,$4,$5)
            ON CONFLICT (tenant_id,game_id,environment_id) DO NOTHING
            RETURNING game_id,environment_id,enabled,version,updated_at,updated_by
            """ : """
            UPDATE certael_game_environments SET enabled=$4, updated_by=$5, updated_at=now(),
              version=version+1
            WHERE tenant_id=$1 AND game_id=$2 AND environment_id=$3 AND version=$6
            RETURNING game_id,environment_id,enabled,version,updated_at,updated_by
            """;
        GameEnvironmentRecord? result = null;
        try
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            command.Parameters.AddWithValue(tenantId); command.Parameters.AddWithValue(gameId);
            command.Parameters.AddWithValue(environmentId); command.Parameters.AddWithValue(enabled);
            command.Parameters.AddWithValue(actor);
            if (expectedVersion != 0) command.Parameters.AddWithValue(expectedVersion);
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken)) result = ReadBinding(reader);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            throw new TenancyException("The game and environment must both be registered first.");
        }
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    /// <summary>
    /// Returns true when the tenant, game, environment, and their binding are all
    /// registered and enabled. Used to optionally gate ticket issuance.
    /// </summary>
    public async ValueTask<bool> IsGameEnvironmentEnabledAsync(string tenantId, string gameId,
        string environmentId, CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SetTenantAsync(connection, transaction, tenantId, cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT EXISTS(
              SELECT 1
              FROM certael_tenant_catalog t
              JOIN certael_tenant_games g ON g.tenant_id=t.tenant_id
              JOIN certael_tenant_environments e ON e.tenant_id=t.tenant_id
              JOIN certael_game_environments b ON b.tenant_id=t.tenant_id
                AND b.game_id=g.game_id AND b.environment_id=e.environment_id
              WHERE t.tenant_id=$1 AND g.game_id=$2 AND e.environment_id=$3
                AND t.enabled AND g.enabled AND e.enabled AND b.enabled)
            """, connection, transaction);
        command.Parameters.AddWithValue(tenantId); command.Parameters.AddWithValue(gameId);
        command.Parameters.AddWithValue(environmentId);
        bool enabled = (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
        await transaction.CommitAsync(cancellationToken);
        return enabled;
    }

    private static async ValueTask RequireTenantAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, string tenantId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT EXISTS(SELECT 1 FROM certael_tenant_catalog WHERE tenant_id=$1)",
            connection, transaction);
        command.Parameters.AddWithValue(tenantId);
        if (!(bool)(await command.ExecuteScalarAsync(cancellationToken))!)
            throw new TenancyException("The tenant is not registered.");
    }

    private static TenantRecord ReadTenant(NpgsqlDataReader reader) => new(
        reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1),
        reader.GetBoolean(2), reader.GetBoolean(3), reader.GetBoolean(4),
        reader.GetFieldValue<DateTimeOffset>(5), reader.GetFieldValue<DateTimeOffset>(6),
        reader.IsDBNull(7) ? null : reader.GetString(7));

    private static GameRecord ReadGame(NpgsqlDataReader reader) => new(
        reader.GetString(0), reader.GetString(1), reader.GetBoolean(2), reader.GetInt64(3),
        reader.GetFieldValue<DateTimeOffset>(4), reader.GetString(5),
        reader.GetFieldValue<DateTimeOffset>(6), reader.GetString(7));

    private static EnvironmentRecord ReadEnvironment(NpgsqlDataReader reader) => new(
        reader.GetString(0), reader.GetString(1), Enum.Parse<EnvironmentTier>(reader.GetString(2)),
        reader.GetBoolean(3), reader.GetInt64(4), reader.GetFieldValue<DateTimeOffset>(5),
        reader.GetString(6), reader.GetFieldValue<DateTimeOffset>(7), reader.GetString(8));

    private static GameEnvironmentRecord ReadBinding(NpgsqlDataReader reader) => new(
        reader.GetString(0), reader.GetString(1), reader.GetBoolean(2), reader.GetInt64(3),
        reader.GetFieldValue<DateTimeOffset>(4), reader.GetString(5));

    private static void Validate(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 128 || !value.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-'))
            throw new TenancyException("Identifier is invalid.");
    }

    private static void ValidateDisplay(string? value, bool optional)
    {
        if (value is null && optional) return;
        if (string.IsNullOrWhiteSpace(value) || value.Length > 128 || value.Any(char.IsControl))
            throw new TenancyException("Display name is invalid.");
    }

    private static void ValidateActor(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 128 || value.Any(char.IsControl))
            throw new TenancyException("Actor is invalid.");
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
