using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using Certael.Server.Agent;
using NSec.Cryptography;

// Short-lived staging fixture only. Trust comes from the host's own private temporary directory.
sealed class AgentTrial : IDisposable
{
    private readonly Key key = Key.Create(SignatureAlgorithm.Ed25519);
    private readonly ConcurrentDictionary<string, string> bound = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> admitted = new();
    private readonly AgentApiLifecycle lifecycle;
    private readonly AgentPolicyClaims policy;
    private readonly string build;
    private const string Id = "relay-test";

    public AgentTrial(string root)
    {
        var time = TimeProvider.System;
        var now = time.GetUtcNow();
        var signer = new AgentGrantSigner(key, Id);
        var policies = new AgentPolicyLifecycleStore(signer, time);
        policy = new AgentPolicyClaims(1, "trial", "local", "arena", "dev", AgentRequirementMode.Required,
            15, 60, 30, "0.1.0", now.AddMinutes(30));
        policies.AddDraft(policy, "fixture");
        policies.Approve("local", "trial", "fixture-a");
        policies.Approve("local", "trial", "fixture-b");
        policies.Promote("local", "trial", AgentPolicyDeploymentStage.Enforced, 0, "fixture");
        var files = new List<ProtectedAgentBuildFile>();
        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            using var file = File.OpenRead(path);
            files.Add(new ProtectedAgentBuildFile(Path.GetRelativePath(root, path).Replace('\\', '/'),
                (ulong)file.Length, SHA256.HashData(file)));
        }
        build = Convert.ToHexStringLower(files.Single(f => f.Path == "godot").Sha256);
        string adapter = File.ReadLines(Path.Combine(root, "project/addons/certael/plugin.cfg"))
            .Single(line => line.StartsWith("version=", StringComparison.Ordinal))[8..].Trim('"');
        var signed = signer.IssueBuildManifest(new(1, "relay-build", "local", "arena", "dev", build,
            files, now.AddSeconds(-10), now.AddHours(1), adapter, "godot", adapter, 1, 1, 1, 1), now);
        var builds = new InMemoryAgentBuildRegistry(time);
        builds.RegisterAsync("local", "arena", "dev", build, "fixture",
            AgentGrantCodec.EncodeSignedBuildManifest(signed), CancellationToken.None).GetAwaiter().GetResult();
        lifecycle = new(signer, new AgentReportVerifier(), new InMemoryAgentSessionStore(time), time, policies, builds);
        using var trust = new FileStream(Path.Combine(root, "..", "trust.json"), FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(trust, new { keys = new[] { new { key_id = Id, revoked = false,
            public_key_hex = Convert.ToHexStringLower(key.PublicKey.Export(KeyBlobFormat.RawPublicKey)),
            not_before_unix = now.AddSeconds(-10).ToUnixTimeSeconds(), not_after_unix = now.AddHours(1).ToUnixTimeSeconds() } } });
    }

    public record Hello(string Token, byte[] Key, string Build);
    public record Submission(string Token, byte[] Report);

    public async Task<IResult> Open(Hello hello, Match match, CancellationToken ct)
    {
        if (hello.Key is not { Length: 32 } || hello.Build != build ||
            match.Subject(hello.Token) is not { } subject || !bound.TryAdd(subject, "pending"))
            return Results.Unauthorized();
        var grant = await lifecycle.LaunchAsync(new("local", "arena", "dev", subject,
            "round", "host", build, hello.Key, policy, TimeSpan.FromMinutes(5)), ct);
        var challenge = await lifecycle.ChallengeAsync("local", "dev", "host", grant.AgentSessionId, ct);
        bound[subject] = grant.AgentSessionId;
        return Results.Ok(new { policy = AgentGrantCodec.EncodeSignedPolicy(grant.Policy),
            grant = AgentGrantCodec.EncodeSignedLaunchGrant(grant.Grant), manifest = grant.SignedBuildManifest,
            challenge = AgentApiCodec.EncodeChallenge(challenge!) });
    }

    public async Task<IResult> Submit(Submission body, Match match, CancellationToken ct)
    {
        // Only a live server-issued player can complete the challenge for that player.
        if (match.Subject(body.Token) is not { } subject || !bound.TryGetValue(subject, out var id) ||
            id is "pending" or "consumed")
            return Results.Unauthorized();
        AgentIntegrityReport report;
        try { report = AgentReportCodec.Decode(body.Report); }
        catch (AgentReportException) { return Results.BadRequest(); }
        if (report.AgentSessionId != id ||
            await lifecycle.SubmitAsync("local", "dev", "host", report, ct) != AgentReportDecision.Accepted)
            return Results.Unauthorized();
        if (!bound.TryUpdate(subject, "consumed", id)) return Results.Unauthorized();
        admitted[subject] = DateTimeOffset.UtcNow.AddSeconds(60);
        return Results.Ok(new { accepted = true });
    }

    public bool Active(string subject) => admitted.TryGetValue(subject, out var until) && until > DateTimeOffset.UtcNow;
    public void Dispose() => key.Dispose();
}
