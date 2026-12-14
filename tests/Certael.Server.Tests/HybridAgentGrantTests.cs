using System.Security.Cryptography;
using Certael.Server.Agent;
using NSec.Cryptography;

namespace Certael.Server.Tests;

public sealed class HybridAgentGrantTests
{
    [Fact]
    public void HybridLaunchAndRevocationUseBothSignatures()
    {
        Assert.SkipUnless(MLDsa.IsSupported, "ML-DSA is unavailable");
        var now = DateTimeOffset.FromUnixTimeSeconds(1800000000);
        using Key ed = Key.Create(SignatureAlgorithm.Ed25519);
        using var pq = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa65);
        var signer = new AgentGrantSigner(new HybridAgentGrantSigningProvider(ed, pq, "stage"));
        var policy = signer.IssuePolicy(new(1, "ranked", "studio", "game", "dev",
            AgentRequirementMode.Required, 10, 30, 10, "0.4.0-alpha.2", now.AddHours(1)), now);
        var manifest = signer.IssueBuildManifest(new(1,"manifest","studio","game","dev","build",
            [new("arena.pck", 4, SHA256.HashData("pack"u8))], now.AddSeconds(-5), now.AddDays(1),
            "0.4.0-alpha.5","godot","0.4.0-alpha.5",1,1,1,1),now);
        var bytes = AgentGrantCodec.EncodeSignedBuildManifest(manifest);
        var grant = signer.IssueLaunchGrant(new(1, "grant", "studio", "game", "dev", "player",
            "match", "build", new byte[32], now, now.AddMinutes(1),
            AgentGrantCodec.PolicyDigest(policy), "server", SHA256.HashData(bytes)), now);
        var revoke = signer.IssueRevocation(new(1,"studio","game","dev","grant","expired",now,
            now.AddMinutes(1)), now);
        void Verify(string domain, byte[] claims, byte[] signature)
        {
            byte[] message = [.. "certael.agent.hybrid.v2\0"u8, 5, .. "stage"u8,
                .. System.Text.Encoding.ASCII.GetBytes("certael.agent." + domain + ".v1\0"), .. claims];
            Assert.Equal(3374, signature.Length);
            Assert.Equal(2, signature[0]);
            Assert.True(SignatureAlgorithm.Ed25519.Verify(ed.PublicKey, message, signature[1..65]));
            Assert.True(pq.VerifyData(message, signature[65..]));
        }
        Verify("policy", policy.Claims, policy.Signature);
        Verify("build-manifest", manifest.Claims, manifest.Signature);
        Verify("launch", grant.Claims, grant.Signature);
        Verify("revocation", revoke.Claims, revoke.Signature);
        var channel = AgentApiCodec.EncodeLaunchChannelBundle(new("grant",policy,grant,now.AddHours(1),bytes));
        Assert.InRange(channel.Length, 10000, 65536);
        // Optional public fixture for the Rust consumer. No private key material.
        if (Environment.GetEnvironmentVariable("CERTAEL_AGENT_VECTOR_DIR") is { Length: > 0 } path)
        {
            File.WriteAllBytes(Path.Combine(path,"channel.bin"), channel);
            File.WriteAllBytes(Path.Combine(path,"revoke.bin"), AgentGrantCodec.EncodeSignedRevocation(revoke));
            File.WriteAllBytes(Path.Combine(path,"ed.bin"), ed.PublicKey.Export(KeyBlobFormat.RawPublicKey));
            File.WriteAllBytes(Path.Combine(path,"pq.bin"), pq.ExportMLDsaPublicKey());
        }
    }
}
