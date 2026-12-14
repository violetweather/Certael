using Certael.Server.Integrations;
using Npgsql;
using System.Security.Cryptography;

namespace Certael.Samples.Mobile;

// Use a separate game database per studio. Run Schema once with a migration role.
// Grant the service account only the required data permissions.
public sealed class PostgresAppAttestStore(NpgsqlDataSource database) : IAppAttestStore
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS game_apple_keys (
            app text NOT NULL, development boolean NOT NULL, key_id text NOT NULL,
            subject text NOT NULL, spki bytea NOT NULL,
            last_counter bigint NOT NULL DEFAULT 0 CHECK (last_counter BETWEEN 0 AND 4294967295),
            PRIMARY KEY (app, development, key_id)
        );
        CREATE TABLE IF NOT EXISTS game_apple_pending (
            digest bytea PRIMARY KEY, app text NOT NULL, development boolean NOT NULL,
            key_id text NOT NULL, expires timestamptz NOT NULL,
            FOREIGN KEY (app, development, key_id)
                REFERENCES game_apple_keys (app, development, key_id) ON DELETE CASCADE
        );
        CREATE INDEX IF NOT EXISTS game_apple_expiry ON game_apple_pending (expires);
        """;

    // Only after successful enrollment, receipt verification and consumption
    // of the enrollment challenge. A duplicate key must never reset a counter.
    public async Task<bool> RegisterVerifiedAsync(AppAttestEnrollment key, CancellationToken token)
    {
        await using var command = database.CreateCommand("""
            INSERT INTO game_apple_keys (app, development, key_id, subject, spki)
            VALUES ($1,$2,$3,$4,$5) ON CONFLICT DO NOTHING
            """);
        BindKey(command, key);
        return await command.ExecuteNonQueryAsync(token) == 1;
    }

    private static void BindKey(NpgsqlCommand command, AppAttestEnrollment key)
    {
        command.Parameters.AddWithValue(key.AppId);
        command.Parameters.AddWithValue(key.Development);
        command.Parameters.AddWithValue(key.KeyId);
        command.Parameters.AddWithValue(key.Subject);
        command.Parameters.AddWithValue(key.SubjectPublicKeyInfo);
    }

    // Bind this challenge to exactly one pending action in your game server.
    public async Task<byte[]> IssueAsync(string appId, bool development, string keyId,
        string subject, CancellationToken token)
    {
        byte[] nonce = RandomNumberGenerator.GetBytes(32);
        await using var command = database.CreateCommand("""
            INSERT INTO game_apple_pending (digest,app,development,key_id,expires)
            SELECT $1,app,development,key_id,clock_timestamp()+interval '90 seconds'
            FROM game_apple_keys WHERE app=$2 AND development=$3 AND key_id=$4 AND subject=$5
            """);
        command.Parameters.AddWithValue(SHA256.HashData(nonce));
        command.Parameters.AddWithValue(appId);
        command.Parameters.AddWithValue(development);
        command.Parameters.AddWithValue(keyId);
        command.Parameters.AddWithValue(subject);
        if (await command.ExecuteNonQueryAsync(token) != 1)
            throw new PlatformProofException("No matching enrollment.");
        return nonce;
    }

    public async ValueTask<AppAttestEnrollment?> ResolveAsync(string appId, string subject,
        byte[] challenge, bool development, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""
            DELETE FROM game_apple_pending p USING game_apple_keys k
            WHERE p.digest=$1 AND p.app=$2 AND p.development=$3 AND p.expires>clock_timestamp()
              AND (k.app,k.development,k.key_id)=(p.app,p.development,p.key_id) AND k.subject=$4
            RETURNING k.key_id,k.spki
            """);
        command.Parameters.AddWithValue(SHA256.HashData(challenge));
        command.Parameters.AddWithValue(appId);
        command.Parameters.AddWithValue(development);
        command.Parameters.AddWithValue(subject);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new(appId, subject, reader.GetString(0), reader.GetFieldValue<byte[]>(1), [], development);
    }

    public async ValueTask<bool> AdvanceAsync(AppAttestEnrollment key, uint counter,
        CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""
            UPDATE game_apple_keys SET last_counter=$6 WHERE app=$1 AND development=$2
            AND key_id=$3 AND subject=$4 AND spki=$5 AND last_counter < $6
            """);
        BindKey(command, key);
        command.Parameters.AddWithValue((long)counter);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task<int> PurgeExpiredAsync(CancellationToken token)
    {
        await using var command = database.CreateCommand(
            "DELETE FROM game_apple_pending WHERE expires <= clock_timestamp()");
        return await command.ExecuteNonQueryAsync(token);
    }
}
