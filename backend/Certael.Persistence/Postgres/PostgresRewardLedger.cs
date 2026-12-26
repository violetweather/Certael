using Certael.Server.Actions;
using Certael.Server.Protections;
using Npgsql;

namespace Certael.Persistence.Postgres;

/// <summary>
/// Shared wallet and single-use grant reference for a game database. Use after the action
/// reservation and inside its transaction. The host alone provisions the grants and windows.
/// </summary>
public static class PostgresRewardLedger
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS game_reward_accounts (
            tenant_id text NOT NULL, game_id text NOT NULL, environment_id text NOT NULL, subject text NOT NULL,
            balance bigint NOT NULL CHECK (balance>=0), awarded bigint NOT NULL CHECK (awarded>=0),
            starts_at timestamptz NOT NULL, ends_at timestamptz NOT NULL CHECK (ends_at>starts_at),
            revision bigint NOT NULL CHECK (revision>=0),
            PRIMARY KEY(tenant_id,game_id,environment_id,subject));
        CREATE TABLE IF NOT EXISTS game_reward_grants (
            tenant_id text NOT NULL, game_id text NOT NULL, environment_id text NOT NULL, subject text NOT NULL,
            grant_id uuid NOT NULL, amount bigint NOT NULL CHECK (amount>0),
            starts_at timestamptz NOT NULL, ends_at timestamptz NOT NULL CHECK (ends_at>starts_at),
            claimed boolean NOT NULL DEFAULT false,
            PRIMARY KEY(tenant_id,game_id,environment_id,subject,grant_id),
            FOREIGN KEY (tenant_id,game_id,environment_id,subject)
              REFERENCES game_reward_accounts(tenant_id,game_id,environment_id,subject));
        ALTER TABLE game_reward_accounts ENABLE ROW LEVEL SECURITY;
        ALTER TABLE game_reward_accounts FORCE ROW LEVEL SECURITY;
        ALTER TABLE game_reward_grants ENABLE ROW LEVEL SECURITY;
        ALTER TABLE game_reward_grants FORCE ROW LEVEL SECURITY;
        DROP POLICY IF EXISTS reward_scope ON game_reward_accounts;
        DROP POLICY IF EXISTS reward_scope ON game_reward_grants;
        CREATE POLICY reward_scope ON game_reward_accounts
            USING (tenant_id=current_setting('certael.tenant_id',true));
        CREATE POLICY reward_scope ON game_reward_grants
            USING (tenant_id=current_setting('certael.tenant_id',true));
        """;

    public static async ValueTask<RuleDecision<RewardSettlement>> ClaimAsync<T>(
        PostgresAuthoritativeTransaction<T> tx, SessionAuthorization session, Guid action,
        Guid grantId, long budget, TimeProvider time, CancellationToken ct)
    {
        tx.RequireReservation(session, action);
        NpgsqlCommand Query(string sql)
        {
            var cmd = new NpgsqlCommand(sql, tx.Connection, tx.Transaction);
            cmd.Parameters.AddWithValue(session.TenantId);
            cmd.Parameters.AddWithValue(session.GameId);
            cmd.Parameters.AddWithValue(session.EnvironmentId);
            cmd.Parameters.AddWithValue(session.PlayerSubject);
            cmd.Parameters.AddWithValue(grantId);
            return cmd;
        }

        RewardGrant grant;
        RewardAccount account;
        await using (var get = Query("""
            SELECT a.balance,a.awarded,a.starts_at,a.ends_at,a.revision,
                   g.amount,g.starts_at,g.ends_at,g.claimed
            FROM game_reward_accounts a JOIN game_reward_grants g
                USING (tenant_id,game_id,environment_id,subject)
            WHERE a.tenant_id=$1 AND a.game_id=$2 AND a.environment_id=$3 AND a.subject=$4
                AND g.grant_id=$5 FOR UPDATE OF a,g
            """))
        await using (var r = await get.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct)) return RuleDecision<RewardSettlement>.Reject("REWARD_UNAVAILABLE");
            account = new(session.PlayerSubject, r.GetInt64(0), r.GetInt64(1), r.GetFieldValue<DateTimeOffset>(2),
                r.GetFieldValue<DateTimeOffset>(3), checked((ulong)r.GetInt64(4)));
            grant = new(grantId, session.PlayerSubject, r.GetInt64(5), r.GetFieldValue<DateTimeOffset>(6),
                r.GetFieldValue<DateTimeOffset>(7), r.GetBoolean(8));
        }
        var decision = AuthoritativeRewardGuard.Evaluate(action, grantId, session.PlayerSubject,
            account, grant, budget, time.GetUtcNow());
        if (!decision.Allowed) return decision;
        if (account.Revision != tx.Revision) return RuleDecision<RewardSettlement>.Reject("STATE_CHANGED");
        await using var apply = Query("""
            WITH consumed AS (
              UPDATE game_reward_grants SET claimed=true
              WHERE tenant_id=$1 AND game_id=$2 AND environment_id=$3 AND subject=$4 AND grant_id=$5
                    AND NOT claimed RETURNING amount)
            UPDATE game_reward_accounts SET balance=balance+amount, awarded=awarded+amount, revision=revision+1
            FROM consumed WHERE tenant_id=$1 AND game_id=$2 AND environment_id=$3 AND subject=$4
            """);
        if (await apply.ExecuteNonQueryAsync(ct) != 1)
            throw new InvalidOperationException("Reward grant transition failed.");
        return decision;
    }
}
