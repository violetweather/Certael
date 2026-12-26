using NSec.Cryptography;
using Certael.Persistence.Postgres;
using Certael.Persistence.Redis;
using Certael.Server.Actions;
using Npgsql;
using StackExchange.Redis;

namespace Certael.Server.Tests;

[Collection("Persistence")]
[Trait("Category", "Integration")]
public class ReplicaTests
{
    [Fact]
    public async Task ConcurrentRewardAcrossSessionsCreditsOneAccountOnce()
    {
        string? cs = Environment.GetEnvironmentVariable("CERTAEL_TEST_POSTGRES");
        if (cs == null) { Assert.Skip("Requires disposable postgres"); return; }
        var ct = TestContext.Current.CancellationToken;
        await using var db = NpgsqlDataSource.Create(cs);
        await new PostgresMigrationRunner(db).ApplyAsync(ct);
        var grant = Guid.NewGuid();
        string subject = grant.ToString("N");
        await using (var schema = db.CreateCommand(PostgresRewardLedger.Schema))
            await schema.ExecuteNonQueryAsync(ct);
        await using (var setup = await db.OpenConnectionAsync(ct))
        await using (var transaction = await setup.BeginTransactionAsync(ct))
        {
            await using var scope = new NpgsqlCommand("SET LOCAL certael.tenant_id='alpha'", setup, transaction);
            await scope.ExecuteNonQueryAsync(ct);
            await using var seed = new NpgsqlCommand("""
                WITH wallet AS (
                  INSERT INTO game_reward_accounts VALUES ('alpha','game','dev',$1,50,0,
                    now()-interval '1 hour',now()+interval '1 hour',0) RETURNING subject)
                INSERT INTO game_reward_grants SELECT 'alpha','game','dev',subject,$2,10,
                    now()-interval '1 hour',now()+interval '1 hour',false FROM wallet
                """, setup, transaction);
            seed.Parameters.AddWithValue(subject);
            seed.Parameters.AddWithValue(grant);
            await seed.ExecuteNonQueryAsync(ct);
            await transaction.CommitAsync(ct);
        }
        async Task<string> Collect()
        {
            var session = new SessionAuthorization(Guid.NewGuid().ToString("N"), "alpha", "game", "dev",
                subject, "match", "host", "build", DateTimeOffset.UtcNow.AddMinutes(2), 1, 100, new byte[32]);
            await new PostgresSessionStore(db).CreateAsync(session, ct);
            var conn = await db.OpenConnectionAsync(ct);
            await using var tx = new PostgresAuthoritativeTransaction<int>(conn, await conn.BeginTransactionAsync(ct),
                0, 0, "alpha", "game", "dev", session.SessionId);
            var action = Guid.NewGuid();
            await tx.ReserveActionAsync<string>(action, ct);
            var claim = await PostgresRewardLedger.ClaimAsync(tx, session, action, grant, 100, TimeProvider.System, ct);
            if (claim.Allowed)
            {
                Assert.Equal(60, claim.Response!.Account.Balance);
                tx.EnqueueAuthoritativeEvent(claim.AuthoritativeEvent!);
                await tx.StageActionResultAsync(ActionResult<string>.Accept(action, "credited", 1), ct);
                await tx.CommitAsync(ct);
            }
            return claim.PublicReason;
        }
        string[] results = await Task.WhenAll(Collect(), Collect());
        Assert.Single(results, x => x == "ACCEPTED");
        Assert.Single(results, x => x == "REWARD_UNAVAILABLE");
    }

    [Fact]
    public async Task RejectionRevertsChangesAndPersistsTheDecisionWithOneConnection()
    {
        string? cs = Environment.GetEnvironmentVariable("CERTAEL_TEST_POSTGRES");
        if (cs == null) { Assert.Skip("Requires disposable postgres"); return; }
        var ct = TestContext.Current.CancellationToken;
        var options = new NpgsqlConnectionStringBuilder(cs) { MaxPoolSize = 1, Timeout = 3 };
        await using var db = NpgsqlDataSource.Create(options.ConnectionString);
        await new PostgresMigrationRunner(db).ApplyAsync(ct);
        using var player = Key.Create(SignatureAlgorithm.Ed25519);
        var session = new SessionAuthorization(Guid.NewGuid().ToString("N"), "alpha", "game", "dev",
            "player", "match", "host", "build", DateTimeOffset.UtcNow.AddMinutes(2), 1, 100,
            player.PublicKey.Export(KeyBlobFormat.RawPublicKey));
        var store = new PostgresSessionStore(db);
        await store.CreateAsync(session, ct);
        var results = new PostgresActionResultStore(db);
        var handler = new AuthoritativeActionHandler<byte[], string, int>(
            new ActionAuthorizer(store, new InMemoryActionAdmissionStore(), new Ed25519ActionProofVerifier(), TimeProvider.System),
            results, async (s, cancel) =>
            {
                var connection = await db.OpenConnectionAsync(cancel);
                return new PostgresAuthoritativeTransaction<int>(connection, await connection.BeginTransactionAsync(cancel),
                    0, 0, s.TenantId, s.GameId, s.EnvironmentId, s.SessionId);
            }, async (_, transaction, cancel) =>
            {
                var tx = (PostgresAuthoritativeTransaction<int>)transaction;
                await using var tentative = new NpgsqlCommand(
                    "UPDATE certael_sessions SET revoked_at=now() WHERE session_id=$1", tx.Connection, tx.Transaction);
                tentative.Parameters.AddWithValue(session.SessionId);
                if (await tentative.ExecuteNonQueryAsync(cancel) != 1)
                    throw new InvalidOperationException("Expected one tentative mutation.");
                return RuleDecision<string>.Reject("OUT_OF_RANGE");
            });
        byte[] payload = [1];
        var action = new AuthorizedAction<byte[]>(session.SessionId, 1, Guid.NewGuid(), "test.use", 1, DateTimeOffset.UtcNow,
            1, payload, payload, new byte[32], new byte[64], RequestSchema: "test.Request.v1",
            SessionBindingDigest: SessionBindingDigest.Compute(session));
        byte[] message = [.. "certael.action.v1\0"u8, .. BinaryActionEnvelopeCodec.EncodeSigned(action)];
        action = action with { PossessionProof = SignatureAlgorithm.Ed25519.Sign(player, message) };
        var reply = await handler.HandleAsync(action, new("test.use", "game", "dev", "match", "host", "build", TenantId: "alpha"), ct);
        Assert.Equal(ActionOutcome.Rejected, reply.Outcome);
        Assert.Null((await store.FindAsync("alpha", session.SessionId, ct))!.RevokedAt);
        Assert.Equal("OUT_OF_RANGE", (await results.FindAsync<string>("alpha", session.SessionId, action.ActionId, ct))!.PublicReason);
    }

    [Fact]
    public async Task SeparateWritersSurviveLostConnectionAndShareTicketAndRevocationState()
    {
        string? cs = Environment.GetEnvironmentVariable("CERTAEL_TEST_POSTGRES");
        if (cs == null) { Assert.Skip("Requires disposable postgres"); return; }
        var ct = TestContext.Current.CancellationToken;
        await using var a = NpgsqlDataSource.Create(cs);
        await using var b = NpgsqlDataSource.Create(cs);
        await new PostgresMigrationRunner(a).ApplyAsync(ct);
        Guid ticket = Guid.NewGuid(), id = Guid.NewGuid();
        var until = DateTimeOffset.UtcNow.AddMinutes(1);
        var redeemed = await Task.WhenAll(new[] { a, b }.Select(db => new PostgresTicketRedemptionStore(db)
            .TryRedeemAsync("alpha", "dev", ticket, until, ct).AsTask()));
        Assert.Single(redeemed, x => x);

        string session = ticket.ToString("N");
        var first = new PostgresSessionStore(a);
        var second = new PostgresSessionStore(b);
        await first.CreateAsync(new(session, "alpha", "game", "dev", "player", "match", "host",
            "build", until, 1, 100, new byte[32], until), ct);
        Assert.NotNull(await second.FindAsync("alpha", session, ct));
        Assert.Null(await second.FindAsync("beta", session, ct));

        // Drop only this test's dedicated, uncommitted game connection.
        await using (var conn = await a.OpenConnectionAsync(ct))
        {
            await using var tx = await conn.BeginTransactionAsync(ct);
            var abandoned = new PostgresAuthoritativeTransaction<int>(conn, tx, 0, 0, "alpha", "game", "dev", session);
            await abandoned.ReserveActionAsync<string>(id, ct);
            await abandoned.StageActionResultAsync(ActionResult<string>.Accept(id, "lost", 1), ct);
            await using var drop = b.CreateCommand("SELECT pg_terminate_backend($1)");
            drop.Parameters.AddWithValue(conn.ProcessID);
            Assert.Equal(true, await drop.ExecuteScalarAsync(ct));
            await Assert.ThrowsAnyAsync<NpgsqlException>(async () =>
            {
                await using var probe = new NpgsqlCommand("SELECT 1", conn, tx);
                await probe.ExecuteScalarAsync(ct);
            });
        }
        var replacement = await b.OpenConnectionAsync(ct);
        await using (var next = new PostgresAuthoritativeTransaction<int>(replacement,
            await replacement.BeginTransactionAsync(ct), 0, 0, "alpha", "game", "dev", session))
        {
            await next.ReserveActionAsync<string>(id, ct);
            await next.StageActionResultAsync(ActionResult<string>.Accept(id, "saved", 1), ct);
            next.EnqueueAuthoritativeEvent(new(Guid.NewGuid(), id, "sample.created", 1, new byte[] { 1 }, DateTimeOffset.UtcNow));
            await next.CommitAsync(ct);
        }
        Assert.Equal("saved", (await new PostgresActionResultStore(a).FindAsync<string>("alpha", session, id, ct))!.Response);
        Assert.True(await second.RevokeAsync("alpha", session, "host", DateTimeOffset.UtcNow, ct));
        Assert.NotNull((await first.FindAsync("alpha", session, ct))!.RevokedAt);
    }

    [Fact]
    public async Task IndependentRedisConnectionsAdmitOneWriterAndResumeFromTheCommittedHead()
    {
        string? cs = Environment.GetEnvironmentVariable("CERTAEL_TEST_REDIS");
        if (cs == null) { Assert.Skip("Requires disposable redis"); return; }
        var ct = TestContext.Current.CancellationToken;
        await using var a = await ConnectionMultiplexer.ConnectAsync(cs);
        await using var b = await ConnectionMultiplexer.ConnectAsync(cs);
        var prefix = "replica-" + Guid.NewGuid().ToString("N");
        var stores = new[] { a, b }.Select(x => new RedisSequenceStore(x, TimeSpan.FromMinutes(2), prefix)).ToArray();
        byte[] digest = new byte[32];
        digest[0] = 1;
        var action = new ActionAdmission("session", "move", 1, new byte[32], digest, DateTimeOffset.UtcNow, "alpha", "dev");
        var policy = ActionAdmissionPolicy.Default;
        var results = await Task.WhenAll(stores.Select(s => s.TryAdmitAsync(action, policy, ct).AsTask()));
        Assert.Single(results, r => r.Allowed);
        await a.CloseAsync();
        Assert.False((await stores[1].TryAdmitAsync(action, policy, ct)).Allowed);
        Assert.True((await stores[1].TryAdmitAsync(action with
            { Sequence = 2, PreviousDigest = digest, ActionDigest = new byte[32] }, policy, ct)).Allowed);
    }
}
