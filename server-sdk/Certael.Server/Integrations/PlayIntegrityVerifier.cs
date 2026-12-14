using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Certael.Server.Integrations;

/// <summary>Explicit opt-in checks for Play Console signals. Defaults preserve the existing policy.</summary>
public sealed record PlayEnvironmentPolicy(bool RequirePlayProtect = false,
    bool RequireNoControllingApps = false, bool RequireStrongIntegrity = false);

/// <summary>Google Play standard requests. Supply an authenticated server-side
/// HTTP client with redirects disabled. Register this verifier with PlatformProofService.</summary>
public sealed class PlayIntegrityVerifier : IPlatformAttestationVerifier
{
    private readonly HttpClient _http;
    private readonly TimeProvider _clock;
    private readonly string _package;
    private readonly bool _requireLicense;
    private readonly Uri _decode;
    private readonly PlayEnvironmentPolicy _environment;

    public string Provider => "google-play-integrity";

    public PlayIntegrityVerifier(HttpClient googleClient, string packageName,
        TimeProvider clock, bool requireLicense = false)
        : this(googleClient, packageName, clock, new PlayEnvironmentPolicy(), requireLicense) { }

    public PlayIntegrityVerifier(HttpClient googleClient, string packageName,
        TimeProvider clock, PlayEnvironmentPolicy environment, bool requireLicense = false)
    {
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        if (!PlatformProofService.Identifier(packageName) || packageName.Split('.').Length < 2
            || packageName.Split('.').Any(part => part.Length == 0 || !char.IsAsciiLetter(part[0])
                || !part.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')))
            throw new ArgumentException("Invalid Android package.", nameof(packageName));
        _package = packageName;
        _http = googleClient;
        _clock = clock;
        _requireLicense = requireLicense;
        _decode = new Uri($"https://playintegrity.googleapis.com/v1/{packageName}:decodeIntegrityToken");
    }

    /// <summary>Compute on the game server for a unique challenge tied to the pending action.</summary>
    public static string RequestHash(string packageName, string subject, ReadOnlySpan<byte> challenge)
    {
        if (!PlatformProofService.Identifier(subject) || !PlatformProofService.Identifier(packageName)
            || challenge.Length != 32) throw new ArgumentException("Invalid Play Integrity binding.");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes($"certael.play-integrity.v1\0{packageName}\0{subject}\0"));
        hash.AppendData(challenge);
        return Convert.ToBase64String(hash.GetHashAndReset()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public async ValueTask<NormalizedPlatformProof> VerifyAttestationAsync(PlatformProofRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.Provider != Provider || request.ApplicationId != _package
            || request.Assertion is not { Length: > 0 and <= 65536 }
            || request.Nonce is not { Length: 32 } || !PlatformProofService.Identifier(request.ExpectedSubject))
            throw new PlatformProofException("Invalid Play Integrity request.");
        var nonce = request.Nonce.ToArray();
        var hash = RequestHash(_package, request.ExpectedSubject, nonce);
        string token = new UTF8Encoding(false, true).GetString(request.Assertion);
        using var message = new HttpRequestMessage(HttpMethod.Post, _decode)
        {
            Content = JsonContent.Create(new { integrityToken = token })
        };
        using var response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(128 * 1024, cancellationToken);
        byte[] bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
        var payload = json.RootElement.GetProperty("tokenPayloadExternal");
        DateTimeOffset now = _clock.GetUtcNow();
        NormalizedPlatformProof Result(PlatformProofTrust trust, string reason) =>
            new(PlatformProofKind.Attestation, Provider, request.ExpectedSubject, _package,
                request.IssuedAt, now, SHA256.HashData(nonce), SHA256.HashData(bytes), trust, reason);
        if (!payload.TryGetProperty("requestDetails", out var details)
            || Text(details, "requestPackageName") != _package || Text(details, "requestHash") != hash
            || !long.TryParse(Text(details, "timestampMillis"), NumberStyles.None, CultureInfo.InvariantCulture, out long ms)
            || ms < request.IssuedAt.ToUnixTimeMilliseconds() || ms > now.ToUnixTimeMilliseconds())
            return Result(PlatformProofTrust.Advisory, "PLAY_REQUEST_UNCONFIRMED");
        if (!payload.TryGetProperty("appIntegrity", out var app)
            || Text(app, "appRecognitionVerdict") != "PLAY_RECOGNIZED" || Text(app, "packageName") != _package)
            return Result(PlatformProofTrust.Advisory, "PLAY_APP_UNCONFIRMED");
        if (_requireLicense && (!payload.TryGetProperty("accountDetails", out var account)
            || Text(account, "appLicensingVerdict") != "LICENSED"))
            return Result(PlatformProofTrust.Advisory, "PLAY_LICENSE_UNCONFIRMED");
        if (!payload.TryGetProperty("deviceIntegrity", out var device)
            || !device.TryGetProperty("deviceRecognitionVerdict", out var labels)
            || labels.ValueKind != JsonValueKind.Array
            || !labels.EnumerateArray().Any(label => label.ValueKind == JsonValueKind.String
                && label.GetString() == "MEETS_DEVICE_INTEGRITY"))
            return Result(PlatformProofTrust.Advisory, "PLAY_DEVICE_UNCONFIRMED");
        if (_environment.RequireStrongIntegrity && !labels.EnumerateArray()
            .Any(x => x.ValueKind == JsonValueKind.String && x.GetString() == "MEETS_STRONG_INTEGRITY"))
            return Result(PlatformProofTrust.Advisory, "PLAY_STRONG_UNCONFIRMED");
        if (_environment.RequirePlayProtect || _environment.RequireNoControllingApps)
        {
            if (!payload.TryGetProperty("environmentDetails", out var detailsEnvironment)
                || detailsEnvironment.ValueKind != JsonValueKind.Object)
                return Result(PlatformProofTrust.Advisory, "PLAY_ENVIRONMENT_UNAVAILABLE");
            if (_environment.RequirePlayProtect && Text(detailsEnvironment, "playProtectVerdict") != "NO_ISSUES")
                return Result(PlatformProofTrust.Advisory, "PLAY_PROTECT_UNCONFIRMED");
            if (_environment.RequireNoControllingApps)
            {
                if (!detailsEnvironment.TryGetProperty("appAccessRiskVerdict", out var risk)
                    || risk.ValueKind != JsonValueKind.Object
                    || !risk.TryGetProperty("appsDetected", out var apps) || apps.ValueKind != JsonValueKind.Array)
                    return Result(PlatformProofTrust.Advisory, "PLAY_ACCESS_UNAVAILABLE");
                foreach (var appSignal in apps.EnumerateArray())
                {
                    if (appSignal.ValueKind != JsonValueKind.String)
                        return Result(PlatformProofTrust.Advisory, "PLAY_ACCESS_UNAVAILABLE");
                    if (appSignal.GetString() is "KNOWN_CONTROLLING" or "UNKNOWN_CONTROLLING")
                        return Result(PlatformProofTrust.Advisory, "PLAY_ACCESS_REVIEW");
                }
            }
        }
        return Result(PlatformProofTrust.Verified, "VERIFIED");
    }

    private static string? Text(JsonElement item, string key) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
