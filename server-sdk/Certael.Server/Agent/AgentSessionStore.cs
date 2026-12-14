namespace Certael.Server.Agent;

public sealed record AgentSessionAdmission(
    VerifiedAgentSession Session, byte[] Challenge, DateTimeOffset ChallengeExpiresAt);

public sealed record AgentStoredHealth(
    string AgentSessionId, string EnvironmentId, string AuthoritativeServerId,
    DateTimeOffset ExpiresAt, DateTimeOffset? LastReportAt, DateTimeOffset? RevokedAt)
{
    public string? ContentStatus { get; init; }
}

/// <summary>Advisory evidence only. A missing observation is valid for legacy clients.</summary>
public static class AgentContentHealth
{
    public static string? Read(AgentIntegrityReport report)
    {
        var values = report.Observations.Where(o => o.Code == "game.content").Take(2).ToArray();
        return values.Length switch
        {
            0 => null,
            1 when values[0].Value is "changed" or "matched" or "pending" => values[0].Value,
            _ => "unavailable"
        };
    }

    internal static AgentSessionHealth Evaluate(string id, DateTimeOffset? last, string? status) =>
        status switch
        {
            "changed" => new(id, "degraded", last, ["AGENT_CONTENT_CHANGED"]),
            "unavailable" => new(id, "degraded", last, ["AGENT_CONTENT_UNAVAILABLE"]),
            _ => new(id, "healthy", last, [])
        };
}

public sealed record AgentPlayerDeletionResult(int SessionsDeleted, int RawReportsDeleted);

public interface IAgentSessionStore
{
    ValueTask CreateAsync(VerifiedAgentSession session, CancellationToken cancellationToken);
    ValueTask<VerifiedAgentSession?> FindAsync(string tenantId, string agentSessionId,
        CancellationToken cancellationToken);
    ValueTask<AgentSessionAdmission?> FindAdmissionAsync(string tenantId, string agentSessionId,
        CancellationToken cancellationToken);
    ValueTask<AgentStoredHealth?> HealthAsync(string tenantId, string agentSessionId,
        CancellationToken cancellationToken);
    ValueTask<bool> SetChallengeAsync(string tenantId, string agentSessionId,
        byte[] challenge, DateTimeOffset expiresAt, CancellationToken cancellationToken);
    ValueTask<bool> CommitReportAsync(string tenantId, AgentIntegrityReport report,
        byte[] canonicalReport, byte[] reportDigest, DateTimeOffset acceptedAt,
        CancellationToken cancellationToken);
    ValueTask<bool> RevokeAsync(string tenantId, string agentSessionId, string reason,
        DateTimeOffset revokedAt, CancellationToken cancellationToken);
    ValueTask<AgentPlayerDeletionResult> DeletePlayerAsync(string tenantId,
        string environmentId, string playerSubject, CancellationToken cancellationToken);
}
