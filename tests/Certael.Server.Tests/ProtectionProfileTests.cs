using System.Security.Cryptography;
using Certael.Server.Protections;

namespace Certael.Server.Tests;

public sealed class ProtectionProfileTests
{
    [Fact]
    public async Task SignedProfileMustBelongToTheActionTenant()
    {
        using var key = ECDsa.Create();
        var verifier = new ProtectionProfileVerifier(new Dictionary<string, ECDsa> { ["key"] = key });
        var signed = new ProtectionProfileCompiler(key, "key").CompileAndSign(Profile("1.0.0"));
        var engine = new Certael.Server.Actions.CertaelServerEngine(null!, null!, TimeProvider.System, verifier);
        var binding = new Certael.Server.Actions.ActionBinding("inventory.craft", "game", "prod", "m", "s", "b",
            TenantId: "other", ProtectionProfileId: "competitive");
        await Assert.ThrowsAsync<ArgumentException>("signedProfile", () =>
            engine.ValidateAndExecuteAsync<int, int, int>(ReadOnlyMemory<byte>.Empty, binding,
                signed, _ => throw new InvalidOperationException(), (_, _) => throw new InvalidOperationException(),
                (_, _, _) => throw new InvalidOperationException(),
                cancellationToken: TestContext.Current.CancellationToken).AsTask());
    }

    [Fact]
    public void SignedProfileDetectsPolicySubstitution()
    {
        using ECDsa key = ECDsa.Create();
        var profile = new ProtectionProfile("tenant", "competitive", "1.0.0", "game", "prod",
            new Dictionary<string, ProtectionActionPolicy>
            {
                ["inventory.craft"] = new("example.Craft.v1", 1, new(10, 10_000), ["economy", "revision"])
            }, new(AdmissionUnavailableMode.Deny, RulesUnavailableMode.Indeterminate));
        SignedProtectionProfile signed = new ProtectionProfileCompiler(key, "rules-key").CompileAndSign(profile);
        var verifier = new ProtectionProfileVerifier(new Dictionary<string, ECDsa> { ["rules-key"] = key });
        Assert.True(verifier.Verify(signed));
        Assert.Equal(profile.TenantId,
            ProtectionProfileCompiler.DeserializeCanonical(signed.CanonicalDocument).TenantId);
        Assert.False(verifier.Verify(signed with { Profile = profile with { EnvironmentId = "other" } }));
    }

    [Fact]
    public void ProfileLifecycleRequiresVerifiedApprovalsAndSupportsRollback()
    {
        using ECDsa key = ECDsa.Create();
        var compiler = new ProtectionProfileCompiler(key, "profile-key");
        var verifier = new ProtectionProfileVerifier(
            new Dictionary<string, ECDsa> { ["profile-key"] = key });
        var lifecycle = new ProtectionProfileLifecycleStore(TimeProvider.System, verifier);
        SignedProtectionProfile first = compiler.CompileAndSign(Profile("1.0.0"));
        SignedProtectionProfile second = compiler.CompileAndSign(Profile("1.1.0"));
        lifecycle.AddDraft(first, "author");
        lifecycle.AddDraft(second, "author");

        lifecycle.Approve("tenant", "competitive", "1.0.0", "reviewer-a");
        lifecycle.Approve("tenant", "competitive", "1.0.0", "reviewer-b");
        lifecycle.Promote("tenant", "competitive", "1.0.0", ProtectionDeploymentStage.Enforced, 0, "operator");
        lifecycle.Approve("tenant", "competitive", "1.1.0", "reviewer-a");
        ProtectionProfileDeployment canary = lifecycle.Promote(
            "tenant", "competitive", "1.1.0", ProtectionDeploymentStage.Canary, 10, "operator");
        Assert.Equal(lifecycle.AppliesToSession(canary, "session"),
            lifecycle.AppliesToSession(canary, "session"));

        ProtectionProfileDeployment restored = lifecycle.Rollback("tenant", "game", "prod", "operator");
        Assert.Equal("1.0.0", restored.SignedProfile.Profile.Version);
        Assert.Equal(ProtectionDeploymentStage.Enforced, restored.Stage);

        SignedProtectionProfile tampered = first with { Signature = new byte[first.Signature.Length] };
        Assert.Throws<ProtectionProfileException>(() =>
            new ProtectionProfileLifecycleStore(TimeProvider.System, verifier)
                .AddDraft(tampered, "author"));
    }

    [Fact]
    public void ProfileLifecycleIsTenantScoped()
    {
        using ECDsa key = ECDsa.Create();
        var compiler = new ProtectionProfileCompiler(key, "profile-key");
        var lifecycle = new ProtectionProfileLifecycleStore(TimeProvider.System,
            new ProtectionProfileVerifier(new Dictionary<string, ECDsa> { ["profile-key"] = key }));
        SignedProtectionProfile first = compiler.CompileAndSign(Profile("1.0.0"));
        SignedProtectionProfile second = compiler.CompileAndSign(
            first.Profile with { TenantId = "other-tenant" });

        lifecycle.AddDraft(first, "author");
        lifecycle.AddDraft(second, "author");

        Assert.Equal("tenant", lifecycle.Get("tenant", "competitive", "1.0.0").SignedProfile.Profile.TenantId);
        Assert.Equal("other-tenant", lifecycle.Get("other-tenant", "competitive", "1.0.0").SignedProfile.Profile.TenantId);
        Assert.Throws<ProtectionProfileException>(() => lifecycle.Get("missing", "competitive", "1.0.0"));
    }

    private static ProtectionProfile Profile(string version) =>
        new("tenant", "competitive", version, "game", "prod",
            new Dictionary<string, ProtectionActionPolicy>
            {
                ["inventory.craft"] = new("example.Craft.v1", 1, new(10, 10_000),
                    ["economy", "revision"])
            }, new(AdmissionUnavailableMode.Deny, RulesUnavailableMode.Indeterminate));

    [Fact]
    public void HybridProfilesRequireBothSignatureHalves()
    {
        Assert.SkipUnless(Certael.Server.Cryptography.HybridSignature.IsSupported, "This platform has no ML-DSA support.");
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using MLDsa postQuantum = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa65);
        var keys = new Dictionary<string, ECDsa> { ["k"] = key };
        var postQuantumKeys = new Dictionary<string, MLDsa> { ["k"] = postQuantum };
        SignedProtectionProfile hybrid = new ProtectionProfileCompiler(key, "k", postQuantum)
            .CompileAndSign(Profile("1.0.0"));
        SignedProtectionProfile classical = new ProtectionProfileCompiler(key, "k")
            .CompileAndSign(Profile("1.0.0"));
        Assert.True(new ProtectionProfileVerifier(keys, postQuantumKeys).Verify(hybrid));
        Assert.False(new ProtectionProfileVerifier(keys, postQuantumKeys).Verify(classical));
        Assert.True(new ProtectionProfileVerifier(keys).Verify(classical));
    }
}
