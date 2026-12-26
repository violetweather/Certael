using System.Security.Cryptography;
using Certael.Persistence.Postgres;
using Certael.Persistence.Redis;
using Certael.Server.Actions;
using Npgsql;
using StackExchange.Redis;

// Private helper for scripts/rehearse-failover.py. Only connect to the new loopback test pair.
if (args.Length != 4 || args[0] is not ("before" or "after") ||
    !Guid.TryParse(args[1], out var ticket) || !ushort.TryParse(args[2], out var pgPort) ||
    !ushort.TryParse(args[3], out var cachePort) ||
    Environment.GetEnvironmentVariable("DRILL_PASSWORD") is not { Length: 48 } secret)
    throw new ArgumentException("Run scripts/rehearse-failover.py to provision the test pair.");
static void Require(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException($"Failover check failed: {name}");
}

using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
var ct = timeout.Token;
bool before = args[0] == "before";
var config = new NpgsqlConnectionStringBuilder
{
    Host = "127.0.0.1", Port = pgPort, Database = "postgres", Username = "postgres", Password = secret
};
await using var db = NpgsqlDataSource.Create(config.ConnectionString);
await using var redis = await ConnectionMultiplexer.ConnectAsync(new ConfigurationOptions
{
    EndPoints = { { "127.0.0.1", cachePort } }, Password = secret, SyncTimeout = 15000
});
if (before) await new PostgresMigrationRunner(db).ApplyAsync(ct);
var until = DateTimeOffset.UtcNow.AddMinutes(5);
var store = new PostgresTicketRedemptionStore(db);
var sessions = new PostgresSessionStore(db);
string session = ticket.ToString("N");
Require(await store.TryRedeemAsync("alpha", "dev", ticket, until, ct) == before, "single-use ticket");
if (before)
    await sessions.CreateAsync(new(session, "alpha", "game", "dev", "player", "round", "host",
        "build", until, 1, 100, new byte[32], until), ct);

var history = new RedisSequenceStore(redis, TimeSpan.FromMinutes(5));
var head = new ActionAdmission(session, "turn", 1, new byte[32], SHA256.HashData(ticket.ToByteArray()),
    DateTimeOffset.UtcNow, "alpha", "dev");
var outcome = await history.TryAdmitAsync(head, ActionAdmissionPolicy.Default, ct);
Require(before ? outcome.Allowed : outcome.PublicReason == "REPLAY_OR_REORDER", "sequence replay");
var connection = await db.OpenConnectionAsync(ct);
await using (var tx = new PostgresAuthoritativeTransaction<int>(connection,
    await connection.BeginTransactionAsync(ct), 0, 0, "alpha", "game", "dev", session))
{
    var reservation = await tx.ReserveActionAsync<string>(ticket, ct);
    if (before)
    {
        Require(reservation.Reserved, "initial action");
        await tx.StageActionResultAsync(ActionResult<string>.Accept(ticket, "saved", 1), ct);
        tx.EnqueueAuthoritativeEvent(new(Guid.NewGuid(), ticket, "drill.event", 1, new byte[] { 1 }, DateTimeOffset.UtcNow));
        await tx.CommitAsync(ct);
    }
    else
    {
        Require(!reservation.Reserved && reservation.ExistingResult?.Response == "saved", "committed action");
        await using var cmd = new NpgsqlCommand("""
            SELECT count(*) FROM certael_outbox
            WHERE tenant_id='alpha' AND session_id=$1 AND action_id=$2
            """, connection, tx.Transaction);
        cmd.Parameters.AddWithValue(session);
        cmd.Parameters.AddWithValue(ticket);
        Require(await cmd.ExecuteScalarAsync(ct) is 1L, "unique outbox event");
    }
}

if (before)
{
    Require(await sessions.RevokeAsync("alpha", session, "host", DateTimeOffset.UtcNow, ct), "revocation");
    // This exercises acknowledged replication. It does not assume that every Redis write is durable.
    Require((long)await redis.GetDatabase().ExecuteAsync("WAIT", 1, 10000) >= 1, "Redis replication");
    Console.WriteLine("PASS primary committed action, outbox, redemption, revocation and sequence");
}
else
{
    Require((await sessions.FindAsync("alpha", session, ct))?.RevokedAt != null, "durable revocation");
    // Test the lower-level sequence store alone. The revoked session must stay closed to gameplay.
    var next = head with { Sequence = 2, PreviousDigest = head.ActionDigest, ActionDigest = new byte[32] };
    Require((await history.TryAdmitAsync(next, ActionAdmissionPolicy.Default, ct)).Allowed, "chain continuation");
    Require(await store.TryRedeemAsync("alpha", "dev", Guid.NewGuid(), until, ct), "writable standby");
    Console.WriteLine("PASS promoted stores retained all five records and accepted new writes");
}
