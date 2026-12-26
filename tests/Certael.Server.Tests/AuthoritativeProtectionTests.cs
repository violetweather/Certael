using System.Collections.Immutable;
using Certael.Server.Evidence;
using Certael.Server.Protections;
using Certael.Persistence.Postgres;
using Certael.Server.Actions;

namespace Certael.Server.Tests;

public sealed class AuthoritativeProtectionTests
{
    [Fact]
    public void RewardSettlementHonorsOwnershipAndTheAccountWindowAcrossSessions()
    {
        var now = DateTimeOffset.UnixEpoch;
        var account = new RewardAccount("p", 10, 80, now, now.AddDays(1), 1);
        var grant = new RewardGrant(Guid.NewGuid(), "p", 20, now, now.AddHours(2), false);
        RuleDecision<RewardSettlement> Claim(RewardAccount state, RewardGrant current) =>
            AuthoritativeRewardGuard.Evaluate(Guid.NewGuid(), current.Id, "p", state, current, 100, now);
        var settled = Claim(account, grant).Response!;
        Assert.True(settled.Grant.Claimed);
        Assert.Equal(30, settled.Account.Balance);
        Assert.Equal(100, settled.Account.AwardedThisWindow);
        Assert.Equal("REWARD_UNAVAILABLE", Claim(settled.Account, settled.Grant).PublicReason);
        Assert.Equal("REWARD_LIMIT", Claim(settled.Account, grant with { Id = Guid.NewGuid() }).PublicReason);
        Assert.False(Claim(account, grant with { Subject = "other" }).Allowed);
        Assert.False(Claim(account, grant with { EndsAt = now }).Allowed);
        Assert.False(Claim(account with { WindowEnd = now }, grant).Allowed);
        Assert.False(Claim(account with { Balance = long.MaxValue }, grant).Allowed);
    }

    [Fact]
    public void FixedServerTicksAndIdlePositionsAreNotActionCadence()
    {
        var now = DateTimeOffset.UnixEpoch;
        var ticks = Enumerable.Range(0, 24).Select(i => new ServerInputObservation(
            now.AddMilliseconds(i * 16), 0, 0, i is 1 or 3 or 4 or 7 or 10 or 12 or 14 or 18,
            now.AddMilliseconds(i * 16), 0, 0, 0)).ToArray();
        var analyzer = new BehavioralAnalyzer();
        Assert.Empty(analyzer.Analyze(ticks));
        Assert.Contains(analyzer.Analyze(ticks.Select(t => t with { PerformedAction = true }).ToArray()),
            item => item.Reason == "IMPROBABLY_REGULAR_INPUT");
    }

    [Fact]
    public void AbilityUsesAuthoritativeTimeResourceAndVisibility()
    {
        DateTimeOffset now = DateTimeOffset.UnixEpoch;
        var guard = new AuthoritativeAbilityGuard(new(10, TimeSpan.FromSeconds(1), 5));
        var actor = new AbilityState(true, 20, now, 3);
        var target = new AbilityTarget("ally", true, true, 5);
        Guid id = Guid.NewGuid();
        RuleDecision<AbilityState> Use(AbilityState state, AbilityTarget? entity, bool path = true) =>
            guard.Evaluate(id, new("ally", state.Revision), state, now, _ => entity, _ => path);
        var result = Use(actor, target);
        Assert.True(result.Allowed);
        Assert.Equal(id, result.AuthoritativeEvent!.ActionId);
        Assert.Equal(new AbilityState(true, 10, now.AddSeconds(1), 4), result.Response);
        Assert.Equal("ABILITY_COOLDOWN", Use(result.Response!, target).PublicReason);
        Assert.True(guard.Evaluate(Guid.NewGuid(), new("ally", 4), result.Response!, now.AddSeconds(1),
            _ => target, _ => true).Allowed);
        Assert.False(Use(actor with { CanAct = false }, target).Allowed);
        Assert.False(Use(actor with { Resource = 9 }, target).Allowed);
        Assert.False(Use(actor, target, false).Allowed);
        Assert.False(Use(actor, target with { Distance = 5.01 }).Allowed);
        Assert.False(Use(actor, target with { Distance = double.NaN }).Allowed);
        Assert.Equal("TARGET_UNAVAILABLE", Use(actor, null).PublicReason);
        Assert.Equal("TARGET_UNAVAILABLE", Use(actor, target with { Visible = false }).PublicReason);
    }

    [Fact]
    public void MovementUsesServerTimeAndRejectsTeleportAndBlockedPath()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var guard = new AuthoritativeMovementGuard(new MovementPolicy(10, 20, 15, TimeSpan.FromSeconds(2)));
        var state = new MovementState(0, 0, 0, 0, 0, 0, now, 4);

        Assert.Equal("MOVEMENT_STEP_EXCEEDED", guard.Evaluate(Guid.NewGuid(),
            new MovementIntent(100, 0, 0, now, 4), state, now.AddSeconds(1), (_, _) => true).PublicReason);
        Assert.Equal("MOVEMENT_PATH_BLOCKED", guard.Evaluate(Guid.NewGuid(),
            new MovementIntent(1, 0, 0, now, 4), state, now.AddSeconds(1), (_, _) => false).PublicReason);
        Assert.True(guard.Evaluate(Guid.NewGuid(), new MovementIntent(1, 0, 0, now, 4),
            state, now.AddSeconds(1), (_, _) => true).Allowed);
    }

    [Fact]
    public void NonFiniteMovementStateCannotReachWorldQueries()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var guard = new AuthoritativeMovementGuard(new MovementPolicy(10, 20, 15, TimeSpan.FromSeconds(2)));
        var valid = new MovementState(0, 0, 0, 0, 0, 0, now, 4);
        foreach (var state in new[] { valid with { VelocityZ = double.NaN }, valid with { X = double.PositiveInfinity } })
        {
            var decision = guard.Evaluate(Guid.NewGuid(), new MovementIntent(1, 0, 0, now, 4),
                state, now.AddSeconds(1), (_, _) => throw new InvalidOperationException("Invalid state reached query."));
            Assert.Equal("INVALID_COORDINATES", decision.PublicReason);
        }
    }

    [Fact]
    public void EconomyAndVisibilityUseAuthoritativeState()
    {
        Assert.False(AuthoritativeEconomyGuard.ValidateDebit(new(101, 2), new(100, 2), 1_000).Passed);
        Assert.False(AuthoritativeEconomyGuard.ValidateDebit(new(5, 1), new(100, 2), 1_000).Passed);
        Assert.True(AuthoritativeEconomyGuard.ValidateDebit(new(5, 2), new(100, 2), 1_000).Passed);
        Assert.False(new AuthoritativeVisibilityGuard().CanTarget("hidden", new HashSet<string> { "visible" }).Passed);
    }

    [Fact]
    public void BehavioralSignalsAreAdvisoryAndClientIntegrityCannotKick()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var samples = Enumerable.Range(0, 10).Select(index => new ServerInputObservation(
            now.AddMilliseconds(index * 10), index % 2 == 0 ? 0 : 90, 0, true)).ToArray();
        Assert.NotEmpty(new BehavioralAnalyzer().Analyze(samples));

        var verifier = new UserModeIntegrityVerifier();
        byte[] expectedHash = new byte[32];
        var expected = new ProtectedBuildManifest("build", [new("game.bin", 10, expectedHash)]);
        var report = new UserModeIntegrityReport("other", new byte[32],
            ImmutableArray<ProtectedBuildFile>.Empty, [], true, now);
        IReadOnlyList<Finding> findings = verifier.Evaluate(report, new byte[32], expected, "tenant", "game", "prod",
            "session", "player", new byte[32], now);
        Verdict verdict = new VerdictEngine(TimeProvider.System).Evaluate(findings);
        Assert.Equal(FindingTrust.ClientOnly, findings[0].Trust);
        Assert.DoesNotContain(verdict.Recommendation,
            new[] { VerdictRecommendation.RecommendKick, VerdictRecommendation.RecommendTemporarySuspension });
    }

    [Fact]
    public void AdvisoryEvidenceRetentionIsCappedAtThirtyDays()
    {
        Finding advisory = new(Guid.NewGuid(), "tenant", "game", "prod", "session", "player",
            "behavior.rule", "1.0.0", new byte[32], null, SignalFamily.BehavioralAnomaly,
            FindingTrust.ClientOnly, 10, 1, DateTimeOffset.UtcNow,
            ImmutableArray<EvidenceField>.Empty);
        Verdict verdict = new VerdictEngine(TimeProvider.System).Evaluate([advisory]);
        EvidenceBundle bundle = EvidenceReplay.Create(verdict, [advisory]);
        Assert.Equal(TimeSpan.FromDays(30),
            PostgresEvidenceStore.RetentionFor(bundle, TimeSpan.FromDays(365)));
    }
}
