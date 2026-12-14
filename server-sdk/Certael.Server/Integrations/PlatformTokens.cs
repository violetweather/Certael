using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Certael.Server.Integrations;

/// <summary>Public verification key published by a platform holder.</summary>
public sealed record PlatformSigningKey(string KeyId, AsymmetricAlgorithm Key);

/// <summary>Supplies the platform's current signing keys (for example from a JWKS endpoint).</summary>
public interface IPlatformSigningKeySource
{
    ValueTask<IReadOnlyList<PlatformSigningKey>> GetKeysAsync(CancellationToken cancellationToken);
}

/// <summary>Expected values for one platform's signed identity tokens.</summary>
public sealed record PlatformTokenOptions(
    string Issuer,
    IReadOnlyCollection<string> Audiences,
    string SubjectClaim = "sub",
    string? ApplicationClaim = null,
    TimeSpan? ClockSkew = null,
    TimeSpan? MaximumLifetime = null,
    IReadOnlyCollection<string>? AllowedAlgorithms = null)
{
    public TimeSpan EffectiveClockSkew => ClockSkew ?? TimeSpan.FromSeconds(60);
    public TimeSpan EffectiveMaximumLifetime => MaximumLifetime ?? TimeSpan.FromHours(24);
    public IReadOnlyCollection<string> EffectiveAlgorithms => AllowedAlgorithms
        ?? ["RS256", "PS256", "ES256", "ES384"];
}

public sealed record ValidatedPlatformToken(string Subject, string? Application,
    IReadOnlyCollection<string> Audiences, DateTimeOffset ExpiresAt, JsonElement Claims, byte[] Payload);

/// <summary>
/// Validates compact JWS identity tokens (RS256, PS256, ES256, ES384) without external
/// dependencies. Rejects "none", unexpected algorithms, unknown key IDs, wrong issuer or
/// audience, and expired, not-yet-valid, or overlong tokens. Encrypted tokens (JWE) are
/// rejected; decrypt them with the platform's relying-party key first.
/// </summary>
public static class PlatformTokenValidator
{
    private const int MaximumTokenLength = 16 * 1024;

    public static async ValueTask<ValidatedPlatformToken> ValidateAsync(string token,
        PlatformTokenOptions options, IPlatformSigningKeySource keys, DateTimeOffset now,
        string provider, CancellationToken cancellationToken)
    {
        string prefix = provider.ToUpperInvariant();
        if (string.IsNullOrEmpty(token) || token.Length > MaximumTokenLength)
            throw new IntegrationException($"{prefix}_TOKEN_INVALID", "Identity token is missing or too large.");
        string[] parts = token.Split('.');
        if (parts.Length == 5)
            throw new IntegrationException($"{prefix}_TOKEN_ENCRYPTED",
                "Encrypted identity tokens must be decrypted before validation.");
        if (parts.Length != 3 || parts.Any(string.IsNullOrEmpty))
            throw new IntegrationException($"{prefix}_TOKEN_INVALID", "Identity token is not a compact JWS.");
        byte[] headerBytes, payload, signature;
        try
        {
            headerBytes = Base64Url(parts[0]);
            payload = Base64Url(parts[1]);
            signature = Base64Url(parts[2]);
        }
        catch (FormatException)
        {
            throw new IntegrationException($"{prefix}_TOKEN_INVALID", "Identity token encoding is invalid.");
        }
        string algorithm, keyId;
        using (JsonDocument header = ParseObject(headerBytes, prefix))
        {
            algorithm = header.RootElement.TryGetProperty("alg", out JsonElement alg)
                && alg.ValueKind == JsonValueKind.String ? alg.GetString()! : "";
            keyId = header.RootElement.TryGetProperty("kid", out JsonElement kid)
                && kid.ValueKind == JsonValueKind.String ? kid.GetString()! : "";
            if (header.RootElement.TryGetProperty("crit", out _))
                throw new IntegrationException($"{prefix}_TOKEN_INVALID", "Critical header parameters are unsupported.");
        }
        if (!options.EffectiveAlgorithms.Contains(algorithm, StringComparer.Ordinal))
            throw new IntegrationException($"{prefix}_TOKEN_ALGORITHM", "Identity token algorithm is not allowed.");
        IReadOnlyList<PlatformSigningKey> available = await keys.GetKeysAsync(cancellationToken);
        PlatformSigningKey[] candidates = available.Where(key => keyId.Length == 0
            ? available.Count == 1 : string.Equals(key.KeyId, keyId, StringComparison.Ordinal)).ToArray();
        if (candidates.Length != 1)
            throw new IntegrationException($"{prefix}_TOKEN_KEY_UNKNOWN", "Identity token signing key is unknown.");
        byte[] signingInput = Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]);
        if (!VerifySignature(algorithm, candidates[0].Key, signingInput, signature))
            throw new IntegrationException($"{prefix}_TOKEN_SIGNATURE", "Identity token signature is invalid.");

        using JsonDocument document = ParseObject(payload, prefix);
        JsonElement claims = document.RootElement;
        if (!TryString(claims, "iss", out string? issuer)
            || !string.Equals(issuer, options.Issuer, StringComparison.Ordinal))
            throw new IntegrationException($"{prefix}_TOKEN_ISSUER", "Identity token issuer is not trusted.");
        string[] audiences = claims.TryGetProperty("aud", out JsonElement aud)
            ? aud.ValueKind switch
            {
                JsonValueKind.String => [aud.GetString()!],
                JsonValueKind.Array => aud.EnumerateArray().Where(value => value.ValueKind == JsonValueKind.String)
                    .Select(value => value.GetString()!).ToArray(),
                _ => []
            }
            : [];
        if (!audiences.Any(value => options.Audiences.Contains(value, StringComparer.Ordinal)))
            throw new IntegrationException($"{prefix}_TOKEN_AUDIENCE", "Identity token audience is not accepted.");
        if (!TryUnix(claims, "exp", out DateTimeOffset expires) || expires + options.EffectiveClockSkew <= now)
            throw new IntegrationException($"{prefix}_TOKEN_EXPIRED", "Identity token is expired.");
        if (TryUnix(claims, "nbf", out DateTimeOffset notBefore) && notBefore - options.EffectiveClockSkew > now)
            throw new IntegrationException($"{prefix}_TOKEN_NOT_YET_VALID", "Identity token is not yet valid.");
        DateTimeOffset issued = TryUnix(claims, "iat", out DateTimeOffset iat) ? iat : now;
        if (issued - options.EffectiveClockSkew > now || expires - issued > options.EffectiveMaximumLifetime)
            throw new IntegrationException($"{prefix}_TOKEN_LIFETIME", "Identity token lifetime is invalid.");
        if (!TryScalar(claims, options.SubjectClaim, out string? subject)
            || !IntegrationValidation.Identifier(subject!))
            throw new IntegrationException($"{prefix}_TOKEN_SUBJECT", "Identity token subject is missing.");
        string? application = null;
        if (options.ApplicationClaim is { Length: > 0 } applicationClaim
            && (!TryScalar(claims, applicationClaim, out application) || string.IsNullOrEmpty(application)))
            throw new IntegrationException($"{prefix}_TOKEN_APPLICATION", "Identity token application is missing.");
        return new ValidatedPlatformToken(subject!, application, audiences, expires, claims.Clone(), payload);
    }

    private static bool VerifySignature(string algorithm, AsymmetricAlgorithm key, byte[] input, byte[] signature)
    {
        try
        {
            return (algorithm, key) switch
            {
                ("RS256", RSA rsa) => rsa.VerifyData(input, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1),
                ("PS256", RSA rsa) => rsa.VerifyData(input, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss),
                ("ES256", ECDsa ecdsa) when ecdsa.KeySize == 256 => ecdsa.VerifyData(input, signature,
                    HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation),
                ("ES384", ECDsa ecdsa) when ecdsa.KeySize == 384 => ecdsa.VerifyData(input, signature,
                    HashAlgorithmName.SHA384, DSASignatureFormat.IeeeP1363FixedFieldConcatenation),
                _ => false
            };
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static JsonDocument ParseObject(byte[] value, string prefix)
    {
        try
        {
            JsonDocument document = JsonDocument.Parse(value, new JsonDocumentOptions { MaxDepth = 16 });
            if (document.RootElement.ValueKind == JsonValueKind.Object) return document;
            document.Dispose();
        }
        catch (JsonException) { }
        throw new IntegrationException($"{prefix}_TOKEN_INVALID", "Identity token JSON is invalid.");
    }

    private static bool TryString(JsonElement claims, string name, out string? value)
    {
        value = claims.TryGetProperty(name, out JsonElement element) && element.ValueKind == JsonValueKind.String
            ? element.GetString() : null;
        return value is not null;
    }

    /// <summary>Reads a string or integer claim (platform account IDs are often numeric).</summary>
    private static bool TryScalar(JsonElement claims, string name, out string? value)
    {
        value = null;
        if (!claims.TryGetProperty(name, out JsonElement element)) return false;
        value = element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number when element.TryGetUInt64(out ulong number) =>
                number.ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => null
        };
        return value is not null;
    }

    private static bool TryUnix(JsonElement claims, string name, out DateTimeOffset value)
    {
        value = default;
        if (!claims.TryGetProperty(name, out JsonElement element) || !element.TryGetInt64(out long seconds)
            || seconds is < 0 or > 253_402_300_799)
            return false;
        value = DateTimeOffset.FromUnixTimeSeconds(seconds);
        return true;
    }

    private static byte[] Base64Url(string value)
    {
        string padded = value.Replace('-', '+').Replace('_', '/');
        padded += new string('=', (4 - padded.Length % 4) % 4);
        return Convert.FromBase64String(padded);
    }
}

/// <summary>
/// Downloads and caches a JSON Web Key Set over HTTPS. Supports RSA and P-256/P-384 EC
/// signing keys. Refreshes on the configured interval and when an unknown key ID appears
/// at most once per minute.
/// </summary>
public sealed class JwksSigningKeySource(HttpClient http, Uri jwksUri, TimeProvider clock,
    TimeSpan? refreshInterval = null) : IPlatformSigningKeySource, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly TimeSpan _refresh = refreshInterval ?? TimeSpan.FromHours(1);
    private IReadOnlyList<PlatformSigningKey> _keys = [];
    private DateTimeOffset _fetchedAt = DateTimeOffset.MinValue;

    public async ValueTask<IReadOnlyList<PlatformSigningKey>> GetKeysAsync(CancellationToken cancellationToken)
    {
        if (jwksUri.Scheme != Uri.UriSchemeHttps)
            throw new IntegrationException("JWKS_INSECURE", "JWKS must be fetched over HTTPS.");
        DateTimeOffset now = clock.GetUtcNow();
        if (now - _fetchedAt < _refresh && _keys.Count > 0) return _keys;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (clock.GetUtcNow() - _fetchedAt < TimeSpan.FromMinutes(1) && _keys.Count > 0) return _keys;
            using HttpResponseMessage response = await http.GetAsync(jwksUri,
                HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is > 256 * 1024)
                throw new IntegrationException("JWKS_TOO_LARGE", "JWKS response is too large.");
            byte[] body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            if (body.Length > 256 * 1024)
                throw new IntegrationException("JWKS_TOO_LARGE", "JWKS response is too large.");
            IReadOnlyList<PlatformSigningKey> parsed = Parse(body);
            if (parsed.Count == 0) throw new IntegrationException("JWKS_EMPTY", "JWKS contains no usable keys.");
            foreach (PlatformSigningKey old in _keys) old.Key.Dispose();
            _keys = parsed;
            _fetchedAt = clock.GetUtcNow();
            return _keys;
        }
        finally
        {
            _gate.Release();
        }
    }

    public static IReadOnlyList<PlatformSigningKey> Parse(byte[] jwks)
    {
        using JsonDocument document = JsonDocument.Parse(jwks, new JsonDocumentOptions { MaxDepth = 8 });
        var keys = new List<PlatformSigningKey>();
        if (!document.RootElement.TryGetProperty("keys", out JsonElement array) || array.ValueKind != JsonValueKind.Array)
            return keys;
        foreach (JsonElement key in array.EnumerateArray())
        {
            if (key.TryGetProperty("use", out JsonElement use) && use.GetString() is { } usage && usage != "sig")
                continue;
            string kid = key.TryGetProperty("kid", out JsonElement id) ? id.GetString() ?? "" : "";
            string kty = key.TryGetProperty("kty", out JsonElement type) ? type.GetString() ?? "" : "";
            try
            {
                if (kty == "RSA")
                {
                    var rsa = RSA.Create();
                    rsa.ImportParameters(new RSAParameters
                    {
                        Modulus = Decode(key, "n"),
                        Exponent = Decode(key, "e")
                    });
                    if (rsa.KeySize < 2048) { rsa.Dispose(); continue; }
                    keys.Add(new PlatformSigningKey(kid, rsa));
                }
                else if (kty == "EC")
                {
                    string crv = key.TryGetProperty("crv", out JsonElement curve) ? curve.GetString() ?? "" : "";
                    ECCurve? named = crv switch { "P-256" => ECCurve.NamedCurves.nistP256,
                        "P-384" => ECCurve.NamedCurves.nistP384, _ => null };
                    if (named is null) continue;
                    var ecdsa = ECDsa.Create();
                    ecdsa.ImportParameters(new ECParameters
                    {
                        Curve = named.Value,
                        Q = new ECPoint { X = Decode(key, "x"), Y = Decode(key, "y") }
                    });
                    keys.Add(new PlatformSigningKey(kid, ecdsa));
                }
            }
            catch (Exception exception) when (exception is CryptographicException or FormatException
                or InvalidOperationException or KeyNotFoundException)
            {
                // Skip malformed keys; a set with no usable key fails closed above.
            }
        }
        return keys;
    }

    private static byte[] Decode(JsonElement key, string name)
    {
        string value = key.GetProperty(name).GetString() ?? throw new FormatException("JWK value is missing.");
        string padded = value.Replace('-', '+').Replace('_', '/');
        padded += new string('=', (4 - padded.Length % 4) % 4);
        return Convert.FromBase64String(padded);
    }

    public void Dispose()
    {
        foreach (PlatformSigningKey key in _keys) key.Key.Dispose();
        _gate.Dispose();
    }
}
