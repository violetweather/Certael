using Certael.Server.Actions;

namespace Certael.Server.Protections;

// The server selects the actor, ability slot and target snapshot inside the current transaction.
public sealed record AbilityIntent(string TargetId, ulong ExpectedRevision);
public sealed record AbilityState(bool CanAct, long Resource, DateTimeOffset ReadyAt, ulong Revision);
public sealed record AbilityPolicy(long Cost, TimeSpan Cooldown, double Range);
public sealed record AbilityTarget(string Id, bool CanReceive, bool Visible, double Distance);

public sealed class AuthoritativeAbilityGuard(AbilityPolicy policy)
{
    public RuleDecision<AbilityState> Evaluate(Guid actionId, AbilityIntent intent, AbilityState actor,
        DateTimeOffset serverNow, Func<string, AbilityTarget?> resolve, Func<AbilityTarget, bool> clearPath)
    {
        if (policy.Cost < 0 || policy.Cooldown < TimeSpan.Zero || !double.IsFinite(policy.Range)
            || policy.Range < 0 || DateTimeOffset.MaxValue - serverNow < policy.Cooldown)
            throw new ArgumentOutOfRangeException(nameof(policy));
        if (actor.Revision != intent.ExpectedRevision) return Reject("STATE_CHANGED");
        if (!actor.CanAct) return Reject("ACTION_UNAVAILABLE");
        if (serverNow < actor.ReadyAt) return Reject("ABILITY_COOLDOWN");
        if (actor.Resource < policy.Cost) return Reject("INSUFFICIENT_RESOURCE");
        if (string.IsNullOrWhiteSpace(intent.TargetId) || intent.TargetId.Length > 128)
            return Reject("TARGET_UNAVAILABLE");
        AbilityTarget? target = resolve(intent.TargetId);
        // Use the same public response for hidden, missing and otherwise unavailable targets.
        if (target is null || target.Id != intent.TargetId || !target.Visible || !target.CanReceive
            || !double.IsFinite(target.Distance) || target.Distance < 0 || target.Distance > policy.Range
            || !clearPath(target)) return Reject("TARGET_UNAVAILABLE");
        var next = actor with
        {
            Resource = actor.Resource - policy.Cost, ReadyAt = serverNow + policy.Cooldown,
            Revision = checked(actor.Revision + 1)
        };
        return RuleDecision<AbilityState>.Accept(next, new AuthoritativeEvent(Guid.NewGuid(),
            actionId, "ability.accepted", 1, ReadOnlyMemory<byte>.Empty, serverNow));
    }

    private static RuleDecision<AbilityState> Reject(string reason) => RuleDecision<AbilityState>.Reject(reason);
}

public sealed record PurchaseIntent(string ItemId, int Quantity, ulong ExpectedRevision);
public sealed record CatalogOffer(string ItemId, long UnitPrice, int MaxPerOrder, long MaxOwned);
public sealed record PurchaseState(long Balance, long Owned, ulong Revision);

public static class AuthoritativePurchaseGuard
{
    /// <summary>Resolve price and ownership from the same trusted game transaction.</summary>
    public static RuleDecision<PurchaseState> Evaluate(Guid actionId, PurchaseIntent intent,
        PurchaseState state, CatalogOffer? offer, DateTimeOffset serverNow)
    {
        if (intent.ExpectedRevision != state.Revision) return Reject("STATE_CHANGED");
        if (offer is null || string.IsNullOrWhiteSpace(intent.ItemId) || intent.ItemId.Length > 128
            || offer.ItemId != intent.ItemId || offer.UnitPrice <= 0) return Reject("ITEM_UNAVAILABLE");
        if (intent.Quantity < 1 || intent.Quantity > offer.MaxPerOrder) return Reject("INVALID_QUANTITY");
        if (state.Owned < 0 || offer.MaxOwned < intent.Quantity || state.Owned > offer.MaxOwned - intent.Quantity)
            return Reject("INVENTORY_LIMIT");
        if (state.Balance < 0 || offer.UnitPrice > state.Balance / intent.Quantity)
            return Reject("INSUFFICIENT_FUNDS");
        var next = new PurchaseState(state.Balance - offer.UnitPrice * intent.Quantity,
            state.Owned + intent.Quantity, checked(state.Revision + 1));
        return RuleDecision<PurchaseState>.Accept(next, new AuthoritativeEvent(Guid.NewGuid(),
            actionId, "purchase.accepted", 1, ReadOnlyMemory<byte>.Empty, serverNow));
    }

    private static RuleDecision<PurchaseState> Reject(string reason) => RuleDecision<PurchaseState>.Reject(reason);
}

/// <summary>Issued by a trusted game service. Load by ID from a locked grant ledger.</summary>
public sealed record RewardGrant(Guid Id, string Subject, long Amount, DateTimeOffset StartsAt,
    DateTimeOffset EndsAt, bool Claimed);
public sealed record RewardAccount(string Subject, long Balance, long AwardedThisWindow,
    DateTimeOffset WindowStart, DateTimeOffset WindowEnd, ulong Revision);
public sealed record RewardSettlement(RewardAccount Account, RewardGrant Grant);

public static class AuthoritativeRewardGuard
{
    /// <summary>Commit both returned rows together with the action result, scoped to the
    /// authenticated player, game and tenant. The player supplies only the grant ID.</summary>
    public static RuleDecision<RewardSettlement> Evaluate(Guid actionId, Guid requestedGrant,
        string authenticatedSubject, RewardAccount account, RewardGrant? grant,
        long windowBudget, DateTimeOffset serverNow)
    {
        if (grant is null || requestedGrant == Guid.Empty || grant.Id != requestedGrant
            || string.IsNullOrWhiteSpace(authenticatedSubject) || grant.Subject != authenticatedSubject
            || account.Subject != authenticatedSubject || grant.Claimed || serverNow < grant.StartsAt
            || serverNow >= grant.EndsAt || grant.Amount <= 0)
            return RuleDecision<RewardSettlement>.Reject("REWARD_UNAVAILABLE");
        if (serverNow < account.WindowStart || serverNow >= account.WindowEnd
            || account.AwardedThisWindow < 0 || account.Balance < 0)
            return RuleDecision<RewardSettlement>.Reject("REWARD_WINDOW_UNAVAILABLE");
        if (windowBudget < grant.Amount || account.AwardedThisWindow > windowBudget - grant.Amount
            || account.Balance > long.MaxValue - grant.Amount)
            return RuleDecision<RewardSettlement>.Reject("REWARD_LIMIT");
        var updated = account with
        {
            Balance = account.Balance + grant.Amount,
            AwardedThisWindow = account.AwardedThisWindow + grant.Amount,
            Revision = checked(account.Revision + 1)
        };
        return RuleDecision<RewardSettlement>.Accept(new(updated, grant with { Claimed = true }),
            new AuthoritativeEvent(Guid.NewGuid(), actionId, "reward.claimed", 1,
                grant.Id.ToByteArray(bigEndian: true), serverNow));
    }
}
