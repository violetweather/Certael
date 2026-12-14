using Certael.Server.Rules;
using Certael.Server.Protections;

namespace Certael.ReferenceGame;

public sealed record ReferenceGameState(
    long Balance,
    IReadOnlyDictionary<string, long> Inventory,
    ulong Revision,
    DateTimeOffset AbilityReadyAt,
    IReadOnlySet<string> VisibleEntities,
    IReadOnlySet<string> ClaimedRewards,
    ReferenceVector Position = default,
    ReferenceVector Velocity = default);

public readonly record struct ReferenceVector(double X, double Y)
{
    public bool Finite => double.IsFinite(X) && double.IsFinite(Y);
    public double Length => Math.Sqrt(X * X + Y * Y);
    public static ReferenceVector operator +(ReferenceVector left, ReferenceVector right) =>
        new(left.X + right.X, left.Y + right.Y);
    public static ReferenceVector operator *(ReferenceVector value, double scale) =>
        new(value.X * scale, value.Y * scale);
}

public readonly record struct ReferenceObstacle(double MinimumX, double MinimumY,
    double MaximumX, double MaximumY)
{
    public bool Valid => double.IsFinite(MinimumX) && double.IsFinite(MinimumY)
        && double.IsFinite(MaximumX) && double.IsFinite(MaximumY)
        && MinimumX <= MaximumX && MinimumY <= MaximumY;
    // Intersect the whole movement segment with the obstacle on both axes.
    public bool Intersects(ReferenceVector start, ReferenceVector end)
    {
        double enter = 0, exit = 1;
        bool Clip(double origin, double delta, double min, double max)
        {
            if (delta == 0) return origin >= min && origin <= max;
            double a = (min - origin) / delta, b = (max - origin) / delta;
            enter = Math.Max(enter, Math.Min(a, b));
            exit = Math.Min(exit, Math.Max(a, b));
            return enter <= exit;
        }
        return Clip(start.X, end.X - start.X, MinimumX, MaximumX)
            && Clip(start.Y, end.Y - start.Y, MinimumY, MaximumY);
    }

    public bool Contains(ReferenceVector point) => point.X >= MinimumX && point.X <= MaximumX
        && point.Y >= MinimumY && point.Y <= MaximumY;
}

public sealed record ReferenceDecision(bool Allowed, string PublicReason, ReferenceGameState State)
{
    public static ReferenceDecision Reject(string reason, ReferenceGameState state) => new(false, reason, state);
    public static ReferenceDecision Accept(ReferenceGameState state) => new(true, "ACCEPTED", state);
}

/// <summary>Small authoritative domain used identically by all engine samples.</summary>
public sealed class ReferenceGameRules
{
    /// <summary>
    /// Applies player input to trusted server state. A client never supplies its
    /// final position, velocity, collision result, or elapsed server tick.
    /// </summary>
    public ReferenceDecision Move(ReferenceGameState state, ReferenceVector input,
        TimeSpan serverDelta, double maximumSpeed, double acceleration,
        IReadOnlyList<ReferenceObstacle> collision)
    {
        if (!input.Finite || input.Length > 1.000_001 || serverDelta <= TimeSpan.Zero
            || serverDelta > TimeSpan.FromMilliseconds(250) || !double.IsFinite(maximumSpeed)
            || !double.IsFinite(acceleration) || maximumSpeed <= 0 || acceleration <= 0
            || collision.Any(value => !value.Valid))
            return ReferenceDecision.Reject("INVALID_MOVEMENT_INPUT", state);
        double seconds = serverDelta.TotalSeconds;
        ReferenceVector velocity = state.Velocity + input * (acceleration * seconds);
        if (velocity.Length > maximumSpeed)
            velocity = velocity * (maximumSpeed / velocity.Length);
        ReferenceVector position = state.Position + velocity * seconds;
        if (!position.Finite || collision.Any(value => value.Intersects(state.Position, position)))
            return ReferenceDecision.Reject("MOVEMENT_BLOCKED", state);
        return ReferenceDecision.Accept(state with
        {
            Position = position,
            Velocity = velocity,
            Revision = checked(state.Revision + 1)
        });
    }

    public ReferenceDecision ServerTeleport(ReferenceGameState state, ReferenceVector destination,
        bool serverAbilityGranted, IReadOnlyList<ReferenceObstacle> collision)
    {
        if (!serverAbilityGranted) return ReferenceDecision.Reject("TELEPORT_NOT_GRANTED", state);
        if (!destination.Finite || collision.Any(value => !value.Valid || value.Contains(destination)))
            return ReferenceDecision.Reject("INVALID_TELEPORT_DESTINATION", state);
        return ReferenceDecision.Accept(state with
        {
            Position = destination,
            Velocity = default,
            Revision = checked(state.Revision + 1)
        });
    }

    public ReferenceDecision Buy(ReferenceGameState state, PurchaseIntent intent,
        IReadOnlyDictionary<string, CatalogOffer> catalog, DateTimeOffset serverNow, Guid actionId)
    {
        if (string.IsNullOrWhiteSpace(intent.ItemId)) return ReferenceDecision.Reject("ITEM_UNAVAILABLE", state);
        var purchase = AuthoritativePurchaseGuard.Evaluate(actionId, intent,
            new(state.Balance, state.Inventory.GetValueOrDefault(intent.ItemId), state.Revision),
            catalog.GetValueOrDefault(intent.ItemId), serverNow);
        if (!purchase.Allowed) return ReferenceDecision.Reject(purchase.PublicReason, state);
        var next = purchase.Response!;
        var items = new Dictionary<string, long>(state.Inventory, StringComparer.Ordinal)
        {
            [intent.ItemId] = next.Owned
        };
        return ReferenceDecision.Accept(state with { Balance = next.Balance, Inventory = items, Revision = next.Revision });
    }

    public ReferenceDecision Purchase(ReferenceGameState state, string itemId,
        long clientClaimedPrice, ulong expectedRevision, IReadOnlyDictionary<string, long> serverPrices)
    {
        if (expectedRevision != state.Revision) return ReferenceDecision.Reject("STATE_CHANGED", state);
        if (!serverPrices.TryGetValue(itemId, out long price) || price <= 0)
            return ReferenceDecision.Reject("INVALID_ITEM", state);
        if (clientClaimedPrice != price) return ReferenceDecision.Reject("PRICE_MISMATCH", state);
        if (state.Balance < price) return ReferenceDecision.Reject("INSUFFICIENT_FUNDS", state);
        try
        {
            var inventory = new Dictionary<string, long>(state.Inventory, StringComparer.Ordinal);
            inventory[itemId] = checked(inventory.GetValueOrDefault(itemId) + 1);
            return ReferenceDecision.Accept(state with {
                Balance = checked(state.Balance - price), Inventory = inventory,
                Revision = checked(state.Revision + 1)
            });
        }
        catch (OverflowException) { return ReferenceDecision.Reject("NUMERIC_OVERFLOW", state); }
    }

    public ReferenceDecision Craft(ReferenceGameState state, string ingredient, string output,
        long quantity, ulong expectedRevision)
    {
        if (expectedRevision != state.Revision) return ReferenceDecision.Reject("STATE_CHANGED", state);
        if (quantity is < 1 or > 100) return ReferenceDecision.Reject("INVALID_QUANTITY", state);
        if (state.Inventory.GetValueOrDefault(ingredient) < quantity)
            return ReferenceDecision.Reject("MISSING_INGREDIENTS", state);
        try
        {
            var inventory = new Dictionary<string, long>(state.Inventory, StringComparer.Ordinal);
            inventory[ingredient] = checked(inventory[ingredient] - quantity);
            inventory[output] = checked(inventory.GetValueOrDefault(output) + quantity);
            return ReferenceDecision.Accept(state with { Inventory = inventory, Revision = checked(state.Revision + 1) });
        }
        catch (OverflowException) { return ReferenceDecision.Reject("NUMERIC_OVERFLOW", state); }
    }

    public ReferenceDecision UseAbility(ReferenceGameState state, DateTimeOffset serverNow, TimeSpan cooldown)
    {
        if (cooldown <= TimeSpan.Zero || cooldown > TimeSpan.FromHours(1))
            throw new ArgumentOutOfRangeException(nameof(cooldown));
        if (serverNow < state.AbilityReadyAt) return ReferenceDecision.Reject("ABILITY_COOLDOWN", state);
        return ReferenceDecision.Accept(state with {
            AbilityReadyAt = serverNow + cooldown, Revision = checked(state.Revision + 1)
        });
    }

    public RuleResult Target(ReferenceGameState state, string entityId) =>
        new Certael.Server.Protections.AuthoritativeVisibilityGuard().CanTarget(entityId, state.VisibleEntities);

    public ReferenceDecision ClaimReward(ReferenceGameState state, string rewardId, long amount)
    {
        if (string.IsNullOrWhiteSpace(rewardId) || amount is < 1 or > 1_000_000)
            return ReferenceDecision.Reject("INVALID_REWARD", state);
        if (state.ClaimedRewards.Contains(rewardId)) return ReferenceDecision.Reject("REWARD_ALREADY_CLAIMED", state);
        try
        {
            var claimed = new HashSet<string>(state.ClaimedRewards, StringComparer.Ordinal) { rewardId };
            return ReferenceDecision.Accept(state with {
                Balance = checked(state.Balance + amount), ClaimedRewards = claimed,
                Revision = checked(state.Revision + 1)
            });
        }
        catch (OverflowException) { return ReferenceDecision.Reject("NUMERIC_OVERFLOW", state); }
    }
}
