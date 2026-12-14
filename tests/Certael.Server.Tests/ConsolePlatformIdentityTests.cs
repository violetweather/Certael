using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Certael.Integrations.Nintendo;
using Certael.Integrations.PlayStation;
using Certael.Integrations.Xbox;
using Certael.Server.Evidence;
using Certael.Server.Integrations;
using Certael.Server.Reports;

namespace Certael.Server.Tests;

public sealed class ConsolePlatformIdentityTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-10-19T12:00:00Z");

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class StaticKeys(params PlatformSigningKey[] keys) : IPlatformSigningKeySource
    {
        public ValueTask<IReadOnlyList<PlatformSigningKey>> GetKeysAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PlatformSigningKey>>(keys);
    }

    private static string Token(ECDsa key, string keyId, object claims, string algorithm = "ES256")
    {
        string header = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new { alg = algorithm, kid = keyId, typ = "JWT" }));
        string payload = Base64Url(JsonSerializer.SerializeToUtf8Bytes(claims));
        byte[] signature = key.SignData(Encoding.ASCII.GetBytes(header + "." + payload), HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return header + "." + payload + "." + Base64Url(signature);
    }

    private static string Base64Url(byte[] value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static object Claims(string issuer = "https://issuer.example", string audience = "app-1",
        long? expires = null, object? subject = null) => new Dictionary<string, object>
    {
        ["iss"] = issuer,
        ["aud"] = audience,
        ["sub"] = subject ?? "player-123",
        ["iat"] = Now.AddMinutes(-1).ToUnixTimeSeconds(),
        ["exp"] = expires ?? Now.AddMinutes(30).ToUnixTimeSeconds(),
    };

    private static ExternalIdentityAssertion Assertion(string provider, string token, string application = "app-1") =>
        new(provider, application, Encoding.ASCII.GetBytes(token), Now.AddMinutes(5));

    [Fact]
    public async Task NintendoAcceptsSignedTokenAndRejectsTampering()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var verifier = new NintendoIdentityVerifier(new StaticKeys(new PlatformSigningKey("k1", key)),
            new PlatformTokenOptions("https://issuer.example", ["app-1"]), new FixedClock(Now));
        string token = Token(key, "k1", Claims());
        VerifiedPlayerIdentity identity = await verifier.VerifyAsync(Assertion("nintendo", token),
            TestContext.Current.CancellationToken);
        Assert.Equal("player-123", identity.Subject);

        string tampered = token[..^4] + (token[^4] == 'A' ? "B" : "A") + token[^3..];
        IntegrationException rejected = await Assert.ThrowsAsync<IntegrationException>(() =>
            verifier.VerifyAsync(Assertion("nintendo", tampered), TestContext.Current.CancellationToken).AsTask());
        Assert.StartsWith("NINTENDO_TOKEN_", rejected.PublicReason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://evil.example", "app-1", "NINTENDO_TOKEN_ISSUER")]
    [InlineData("https://issuer.example", "app-2", "NINTENDO_TOKEN_AUDIENCE")]
    public async Task NintendoRejectsWrongIssuerOrAudience(string issuer, string audience, string reason)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var verifier = new NintendoIdentityVerifier(new StaticKeys(new PlatformSigningKey("k1", key)),
            new PlatformTokenOptions("https://issuer.example", ["app-1"]), new FixedClock(Now));
        IntegrationException rejected = await Assert.ThrowsAsync<IntegrationException>(() => verifier.VerifyAsync(
            Assertion("nintendo", Token(key, "k1", Claims(issuer, audience))),
            TestContext.Current.CancellationToken).AsTask());
        Assert.Equal(reason, rejected.PublicReason);
    }

    [Fact]
    public async Task ExpiredTokensAndNoneAlgorithmAreRejected()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var options = new PlatformTokenOptions("https://issuer.example", ["app-1"]);
        var keys = new StaticKeys(new PlatformSigningKey("k1", key));
        IntegrationException expired = await Assert.ThrowsAsync<IntegrationException>(() =>
            PlatformTokenValidator.ValidateAsync(Token(key, "k1", Claims(expires: Now.AddMinutes(-10).ToUnixTimeSeconds())),
                options, keys, Now, "test", TestContext.Current.CancellationToken).AsTask());
        Assert.Equal("TEST_TOKEN_EXPIRED", expired.PublicReason);
        string none = Base64Url(Encoding.ASCII.GetBytes("{\"alg\":\"none\"}")) + "."
            + Base64Url(JsonSerializer.SerializeToUtf8Bytes(Claims())) + ".AA";
        IntegrationException algorithm = await Assert.ThrowsAsync<IntegrationException>(() =>
            PlatformTokenValidator.ValidateAsync(none, options, keys, Now, "test",
                TestContext.Current.CancellationToken).AsTask());
        Assert.Equal("TEST_TOKEN_ALGORITHM", algorithm.PublicReason);
    }

    [Fact]
    public async Task XboxRequiresDecryptorForEncryptedTokensAndChecksSandbox()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var options = new XboxTokenOptions(new PlatformTokenOptions("https://xsts.example", ["rp://game"],
            SubjectClaim: "xid"), "xbox-title-1", SandboxClaim: "sbx", ExpectedSandbox: "RETAIL");
        var keys = new StaticKeys(new PlatformSigningKey("k1", key));
        var verifier = new XboxIdentityVerifier(null, keys, options, new FixedClock(Now));
        IntegrationException encrypted = await Assert.ThrowsAsync<IntegrationException>(() => verifier.VerifyAsync(
            Assertion("xbox", "a.b.c.d.e", "xbox-title-1"), TestContext.Current.CancellationToken).AsTask());
        Assert.Equal("XBOX_TOKEN_ENCRYPTED", encrypted.PublicReason);

        string sandboxed = Token(key, "k1", new Dictionary<string, object>
        {
            ["iss"] = "https://xsts.example", ["aud"] = "rp://game", ["xid"] = 2535405290000000L,
            ["sbx"] = "XDKS.1", ["iat"] = Now.ToUnixTimeSeconds(), ["exp"] = Now.AddHours(1).ToUnixTimeSeconds()
        });
        IntegrationException sandbox = await Assert.ThrowsAsync<IntegrationException>(() => verifier.VerifyAsync(
            Assertion("xbox", sandboxed, "xbox-title-1"), TestContext.Current.CancellationToken).AsTask());
        Assert.Equal("XBOX_SANDBOX_MISMATCH", sandbox.PublicReason);
    }

    private sealed class PsnClient(string environment) : IPsnAuthorizationClient
    {
        public ValueTask<PsnAuthorizationResult> ExchangeAuthorizationCodeAsync(string clientId,
            string authorizationCode, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new PsnAuthorizationResult(true, "1234567890", clientId, environment,
                Encoding.UTF8.GetBytes("{\"accountId\":\"1234567890\"}")));
    }

    [Fact]
    public async Task PlayStationRejectsDevelopmentEnvironmentInProduction()
    {
        var production = new PlayStationAuthorizationCodeVerifier(new PsnClient("np"), "np", new FixedClock(Now));
        Assert.Equal("1234567890", (await production.VerifyAsync(Assertion("psn", "code"),
            TestContext.Current.CancellationToken)).Subject);
        var mismatched = new PlayStationAuthorizationCodeVerifier(new PsnClient("sp-int"), "np", new FixedClock(Now));
        IntegrationException rejected = await Assert.ThrowsAsync<IntegrationException>(() => mismatched.VerifyAsync(
            Assertion("psn", "code"), TestContext.Current.CancellationToken).AsTask());
        Assert.Equal("PSN_ENVIRONMENT_MISMATCH", rejected.PublicReason);
    }

    [Fact]
    public void JwksParserSkipsWeakAndEncryptionKeys()
    {
        using var rsa = RSA.Create(2048);
        RSAParameters parameters = rsa.ExportParameters(false);
        using var weak = RSA.Create(1024);
        RSAParameters weakParameters = weak.ExportParameters(false);
        byte[] jwks = JsonSerializer.SerializeToUtf8Bytes(new
        {
            keys = new object[]
            {
                new { kty = "RSA", kid = "good", use = "sig", n = Base64Url(parameters.Modulus!), e = Base64Url(parameters.Exponent!) },
                new { kty = "RSA", kid = "weak", use = "sig", n = Base64Url(weakParameters.Modulus!), e = Base64Url(weakParameters.Exponent!) },
                new { kty = "RSA", kid = "enc", use = "enc", n = Base64Url(parameters.Modulus!), e = Base64Url(parameters.Exponent!) },
            }
        });
        IReadOnlyList<PlatformSigningKey> keys = JwksSigningKeySource.Parse(jwks);
        Assert.Equal(new[] { "good" }, keys.Select(key => key.KeyId));
        foreach (PlatformSigningKey key in keys) key.Key.Dispose();
    }

    [Fact]
    public void PlayerReportsReachManualReviewOnlyAtThreshold()
    {
        var policy = new PlayerReportEscalationPolicy("default", "1", 5, TimeSpan.FromHours(24));
        var engine = new VerdictEngine(new FixedClock(Now));
        PlayerReportEvidenceInput Report(int index) => new(Guid.NewGuid(), "wallhack", $"match-{index}",
            Convert.ToHexString(SHA256.HashData(BitConverter.GetBytes(index))).ToLowerInvariant(), Now);
        EvidenceBundle below = PlayerReportEvidence.Build("studio", "arena", "production", "player-1",
            Enumerable.Range(0, 4).Select(Report).ToArray(), policy, engine);
        Assert.NotEqual(VerdictRecommendation.RecommendManualReview, below.Verdict.Recommendation);
        EvidenceBundle at = PlayerReportEvidence.Build("studio", "arena", "production", "player-1",
            Enumerable.Range(0, 5).Select(Report).ToArray(), policy, engine);
        Assert.Equal(VerdictRecommendation.RecommendManualReview, at.Verdict.Recommendation);
        Assert.All(at.Findings, finding => Assert.Equal(FindingTrust.ClientOnly, finding.Trust));
        Assert.Equal("player-reports:default", at.SignedPolicyId);
        Assert.True(EvidenceReplay.Verify(at, engine));
    }
}
