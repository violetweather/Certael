using System.Net;
using System.Net.Http.Json;
using Certael.Server.Integrations;

namespace Certael.Server.Tests;

public sealed class PlayIntegrityTests
{
    private const string Package = "com.example.arena";
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1800000000);
    private static readonly PlatformProofRequest Request = new("google-play-integrity", Package,
        "player-1", "opaque-token"u8.ToArray(), new byte[32], Now.AddSeconds(-5));
    private static readonly PlatformProofPolicy Policy = new(Request.Provider, PlatformProofKind.Attestation,
        PlatformProofRequirement.Required, TimeSpan.FromSeconds(60), Package);
    private sealed class Clock : TimeProvider { public override DateTimeOffset GetUtcNow() => Now; }

    private sealed class Google(string scenario) : HttpMessageHandler
    {
        public bool Called { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken token)
        {
            if (message.Method != HttpMethod.Post || message.RequestUri?.AbsoluteUri !=
                "https://playintegrity.googleapis.com/v1/com.example.arena:decodeIntegrityToken"
                || !(await message.Content!.ReadAsStringAsync(token)).Contains("opaque-token"))
                throw new InvalidOperationException();
            Called = true;
            if (scenario == "outage") return new(HttpStatusCode.ServiceUnavailable);
            var hash = PlayIntegrityVerifier.RequestHash(Package, Request.ExpectedSubject, Request.Nonce);
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { tokenPayloadExternal = new
                {
                    requestDetails = new { requestPackageName = scenario == "package" ? "com.example.other" : Package,
                        requestHash = scenario == "binding" ? "different" : hash,
                        timestampMillis = Now.AddSeconds(scenario == "old" ? -6 : -2).ToUnixTimeMilliseconds().ToString() },
                    appIntegrity = new { appRecognitionVerdict = "PLAY_RECOGNIZED", packageName = Package },
                    accountDetails = new { appLicensingVerdict = scenario == "license" ? "UNEVALUATED" : "LICENSED" },
                    environmentDetails = scenario == "no-data" ? null : new {
                        playProtectVerdict = scenario == "unconfirmed" ? "UNEVALUATED" : "NO_ISSUES",
                        appAccessRiskVerdict = new { appsDetected = scenario == "no-risk" ? null :
                            new[] { scenario == "control" ? "UNKNOWN_CONTROLLING" : "KNOWN_CAPTURING" } } },
                    deviceIntegrity = new { deviceRecognitionVerdict = scenario == "strong"
                        ? new[] { "MEETS_DEVICE_INTEGRITY", "MEETS_STRONG_INTEGRITY" }
                        : new[] { scenario == "basic"
                        ? "MEETS_BASIC_INTEGRITY" : "MEETS_DEVICE_INTEGRITY" } }
                }})
            };
        }
    }

    [Theory]
    [InlineData("no-data","PLAY_ENVIRONMENT_UNAVAILABLE")]
    [InlineData("no-risk","PLAY_ACCESS_UNAVAILABLE")]
    [InlineData("unconfirmed","PLAY_PROTECT_UNCONFIRMED")]
    [InlineData("control","PLAY_ACCESS_REVIEW")]
    [InlineData("valid","VERIFIED")]
    [InlineData("strong","VERIFIED")]
    public async Task OptInEnvironmentPolicyPreservesCaptureAndMissingSignalDistinctions(string scenario, string reason)
    {
        using var http = new HttpClient(new Google(scenario));
        var provider = new PlayIntegrityVerifier(http, Package, new Clock(),
            new PlayEnvironmentPolicy(true,true,scenario == "strong"));
        var result = await provider.VerifyAttestationAsync(Request, TestContext.Current.CancellationToken);
        Assert.Equal(reason, result.PublicReason);
        Assert.Equal(reason == "VERIFIED", result.Trust == PlatformProofTrust.Verified);
    }

    [Theory]
    [InlineData("valid", "VERIFIED")]
    [InlineData("no-data", "VERIFIED")]
    [InlineData("control", "VERIFIED")]
    [InlineData("package", "ADVISORY")]
    [InlineData("binding", "ADVISORY")]
    [InlineData("basic", "ADVISORY")]
    [InlineData("license", "ADVISORY")]
    [InlineData("old", "ADVISORY")]
    [InlineData("outage", "PLATFORM_PROOF_REQUIRED")]
    public async Task UsesProviderVerdictsWithNormalPolicyAndReplayHandling(string scenario, string expected)
    {
        var clock = new Clock();
        using var google = new Google(scenario);
        using var http = new HttpClient(google);
        var verifier = new PlayIntegrityVerifier(http, Package, clock, requireLicense: true);
        var proofs = new PlatformProofService([], [verifier], new InMemoryPlatformProofReplayStore(clock), clock);
        var token = TestContext.Current.CancellationToken;
        var result = await proofs.VerifyAsync(Policy, Request, token);
        Assert.True(google.Called);
        Assert.Equal(expected, result.PublicReason);
        Assert.Equal(expected == "VERIFIED", result.RequirementSatisfied);
        if (expected == "VERIFIED")
            Assert.Equal("PLATFORM_PROOF_REPLAY", (await proofs.VerifyAsync(Policy, Request, token)).PublicReason);
        if (scenario == "outage")
            Assert.True((await proofs.VerifyAsync(Policy with { Requirement = PlatformProofRequirement.Optional },
                Request, token)).RequirementSatisfied);
    }
}
