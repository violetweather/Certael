using Certael.ReferenceGame;

namespace Certael.Server.Tests;

public sealed class ReferenceGameAdversarialTests
{
    private static ReferenceGameState State() => new(100,
        new Dictionary<string, long> { ["wood"] = 5 }, 1, DateTimeOffset.UnixEpoch,
        new HashSet<string> { "visible" }, new HashSet<string>());

    [Fact]
    public void ServerCatalogAppliesPriceAndInventoryTogether()
    {
        var rules = new ReferenceGameRules();
        var state = State();
        var catalog = new Dictionary<string, Certael.Server.Protections.CatalogOffer>
        {
            ["wood"] = new("wood", 50, 2, 7),
            ["rare"] = new("rare", long.MaxValue, 2, 7)
        };
        ReferenceDecision Buy(string id, int count) => rules.Buy(state, new(id, count, 1), catalog,
            DateTimeOffset.UnixEpoch, Guid.NewGuid());
        var result = Buy("wood", 2);
        Assert.True(result.Allowed);
        Assert.Equal(0, result.State.Balance);
        Assert.Equal(7, result.State.Inventory["wood"]);
        Assert.Equal(5, state.Inventory["wood"]);
        Assert.Equal("INSUFFICIENT_FUNDS", Buy("rare", 2).PublicReason);
        Assert.Equal("INVALID_QUANTITY", Buy("wood", 3).PublicReason);
        Assert.Equal("ITEM_UNAVAILABLE", Buy("gone", 1).PublicReason);
        Assert.Equal("STATE_CHANGED", rules.Buy(result.State, new("wood", 1, 1), catalog,
            DateTimeOffset.UnixEpoch, Guid.NewGuid()).PublicReason);
        Assert.Equal("INVENTORY_LIMIT", rules.Buy(result.State, new("wood", 1, 2), catalog,
            DateTimeOffset.UnixEpoch, Guid.NewGuid()).PublicReason);
    }

    [Fact]
    public void ServerChecksEntireMovementSegment()
    {
        var wall = new ReferenceObstacle(0.25, -1, 0.3, 1);
        Assert.True(wall.Intersects(new(0, 0), new(1, 0)));
        Assert.True(wall.Intersects(new(1, 0), new(0, 0)));
        Assert.False(wall.Intersects(new(0, 2), new(1, 2)));
        Assert.False(new ReferenceGameRules().Move(State(), new(1, 0),
            TimeSpan.FromMilliseconds(250), 10, 20, [wall]).Allowed);
    }

    [Fact]
    public void ClientCannotForgeEconomyInventoryVisibilityCooldownOrRewards()
    {
        var rules = new ReferenceGameRules(); var state = State();
        Assert.Equal("PRICE_MISMATCH", rules.Purchase(state, "sword", 1, 1,
            new Dictionary<string, long> { ["sword"] = 50 }).PublicReason);
        Assert.Equal("STATE_CHANGED", rules.Purchase(state, "sword", 50, 0,
            new Dictionary<string, long> { ["sword"] = 50 }).PublicReason);
        Assert.Equal("INVALID_QUANTITY", rules.Craft(state, "wood", "plank", -1, 1).PublicReason);
        Assert.Equal("MISSING_INGREDIENTS", rules.Craft(state, "wood", "plank", 6, 1).PublicReason);
        Assert.False(rules.Target(state, "hidden").Passed);

        var wall = new ReferenceObstacle(0.5, -1, 2, 1);
        Assert.Equal("INVALID_MOVEMENT_INPUT", rules.Move(state,
            new ReferenceVector(2, 0), TimeSpan.FromMilliseconds(50), 10, 20, []).PublicReason);
        ReferenceDecision moved = rules.Move(state, new ReferenceVector(1, 0),
            TimeSpan.FromMilliseconds(50), 10, 20, []);
        Assert.True(moved.Allowed);
        Assert.NotEqual(new ReferenceVector(1_000, 1_000), moved.State.Position);
        Assert.Equal("MOVEMENT_BLOCKED", rules.Move(state, new ReferenceVector(1, 0),
            TimeSpan.FromMilliseconds(250), 10, 20, [wall]).PublicReason);
        Assert.Equal("TELEPORT_NOT_GRANTED", rules.ServerTeleport(state,
            new ReferenceVector(500, 500), false, []).PublicReason);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        ReferenceDecision first = rules.UseAbility(state, now, TimeSpan.FromSeconds(5));
        Assert.True(first.Allowed);
        Assert.Equal("ABILITY_COOLDOWN", rules.UseAbility(first.State, now.AddSeconds(1),
            TimeSpan.FromSeconds(5)).PublicReason);
        ReferenceDecision reward = rules.ClaimReward(state, "match-1", 10);
        Assert.True(reward.Allowed);
        Assert.Equal("REWARD_ALREADY_CLAIMED", rules.ClaimReward(reward.State, "match-1", 10).PublicReason);
    }
}
