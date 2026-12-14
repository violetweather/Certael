using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using NSec.Cryptography;

namespace Certael.Installer;

public sealed record SignedSuiteManifest(
    [property: JsonPropertyName("schema_version")] uint SchemaVersion,
    [property: JsonPropertyName("key_id")] string KeyId,
    [property: JsonPropertyName("manifest_base64")] string ManifestBase64,
    [property: JsonPropertyName("manifest_sha256")] string ManifestSha256,
    [property: JsonPropertyName("signature_base64")] string SignatureBase64);

public sealed record SuiteVerificationKey(
    string KeyId, byte[] PublicKey, DateTimeOffset NotBefore,
    DateTimeOffset NotAfter, bool Revoked = false)
{
    public byte[]? MlDsa65PublicKey { get; init; }
}

public sealed class SuiteVerificationKeyRing(IEnumerable<SuiteVerificationKey> keys)
{
    private readonly IReadOnlyDictionary<string, SuiteVerificationKey> values = keys
        .ToDictionary(value => value.KeyId, StringComparer.Ordinal);

    public SuiteVerificationKey Active(string keyId, DateTimeOffset now)
    {
        if (!values.TryGetValue(keyId, out SuiteVerificationKey? key) || key.Revoked
            || now < key.NotBefore || now >= key.NotAfter || key.PublicKey.Length != 32)
            throw new CryptographicException("Suite signing key is unavailable, expired, or revoked.");
        return key;
    }
}

public sealed record SuiteTrustStore(
    [property: JsonPropertyName("keys")] IReadOnlyList<SuiteTrustStoreKey> Keys);

public sealed record SuiteTrustStoreKey(
    [property: JsonPropertyName("key_id")] string KeyId,
    [property: JsonPropertyName("public_key_hex")] string PublicKeyHex,
    [property: JsonPropertyName("not_before_unix")] long NotBeforeUnix,
    [property: JsonPropertyName("not_after_unix")] long NotAfterUnix,
    [property: JsonPropertyName("revoked")] bool Revoked)
{
    [JsonPropertyName("ml_dsa_65_public_key_base64")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MlDsa65PublicKeyBase64 { get; init; }
}

public static class SuiteTrustStoreCodec
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static SuiteVerificationKeyRing Decode(ReadOnlySpan<byte> content)
    {
        if (content.Length is <= 0 or > 1024 * 1024)
            throw new ConfigurationException("Suite trust store is missing or too large.");
        SuiteTrustStore source;
        try
        {
            source = JsonSerializer.Deserialize<SuiteTrustStore>(content, Json)
                ?? throw new ConfigurationException("Suite trust store is empty.");
        }
        catch (JsonException exception)
        {
            throw new ConfigurationException("Suite trust store JSON is invalid.", exception);
        }
        if (source.Keys.Count is 0 or > 64
            || source.Keys.Select(value => value.KeyId).Distinct(StringComparer.Ordinal).Count()
                != source.Keys.Count)
            throw new ConfigurationException("Suite trust store keys are missing or duplicated.");
        var keys = new List<SuiteVerificationKey>(source.Keys.Count);
        foreach (SuiteTrustStoreKey key in source.Keys)
        {
            byte[] publicKey;
            byte[]? pq = null;
            try
            {
                publicKey = Convert.FromHexString(key.PublicKeyHex);
                if (key.MlDsa65PublicKeyBase64 is not null)
                    pq = Convert.FromBase64String(key.MlDsa65PublicKeyBase64);
            }
            catch (FormatException exception)
            {
                throw new ConfigurationException("Suite trust store public key is invalid.", exception);
            }
            if (publicKey.Length != 32 || pq is { Length: not 1952 } || key.NotAfterUnix <= key.NotBeforeUnix)
                throw new ConfigurationException("Suite trust store key metadata is invalid.");
            keys.Add(new SuiteVerificationKey(key.KeyId, publicKey,
                DateTimeOffset.FromUnixTimeSeconds(key.NotBeforeUnix),
                DateTimeOffset.FromUnixTimeSeconds(key.NotAfterUnix), key.Revoked) { MlDsa65PublicKey = pq });
        }
        return new SuiteVerificationKeyRing(keys);
    }

    public static async Task<SuiteVerificationKeyRing> LoadAsync(string path,
        CancellationToken cancellationToken)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.LinkTarget is not null || info.Length is <= 0 or > 1024 * 1024)
            throw new ConfigurationException("Suite trust store file is missing or invalid.");
        return Decode(await File.ReadAllBytesAsync(path, cancellationToken));
    }
}

public static class SignedSuiteManifestCodec
{
    private static readonly byte[] Domain = "certael.suite-manifest.v1\0"u8.ToArray();
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static SignedSuiteManifest Sign(ReadOnlySpan<byte> canonicalManifest,
        Key privateKey, string keyId) => Sign(canonicalManifest, privateKey, keyId, null);

    public static SignedSuiteManifest Sign(ReadOnlySpan<byte> canonicalManifest,
        Key privateKey, string keyId, MLDsa? mlDsa65)
    {
        if (canonicalManifest.Length is 0 or > 4 * 1024 * 1024)
            throw new ArgumentException("Suite manifest size is invalid.");
        ValidateKeyId(keyId);
        if (mlDsa65 is not null && mlDsa65.Algorithm != MLDsaAlgorithm.MLDsa65)
            throw new CryptographicException("Suite manifests require ML-DSA-65.");
        uint version = mlDsa65 is null ? 1u : 2u;
        byte[] signedBytes = Message(version, keyId, canonicalManifest);
        byte[] signature = SignatureAlgorithm.Ed25519.Sign(privateKey, signedBytes);
        if (mlDsa65 is not null)
            signature = [.. signature, .. mlDsa65.SignData(signedBytes)];
        return new SignedSuiteManifest(version, keyId,
            Convert.ToBase64String(canonicalManifest),
            Convert.ToHexString(SHA256.HashData(canonicalManifest)).ToLowerInvariant(),
            Convert.ToBase64String(signature));
    }

    private static byte[] Message(uint version, string keyId, ReadOnlySpan<byte> manifest)
    {
        if (version == 1) return [.. Domain, .. manifest];
        // Key IDs are restricted to printable identifiers without NUL.
        return [.. "certael.suite-manifest.v2.ed25519.ml-dsa-65\0"u8,
            .. System.Text.Encoding.ASCII.GetBytes(keyId), 0, .. manifest];
    }

    public static CertaelSuiteManifest Verify(ReadOnlySpan<byte> envelopeBytes,
        SuiteVerificationKeyRing keyRing, DateTimeOffset now)
    {
        if (envelopeBytes.Length is 0 or > 6 * 1024 * 1024)
            throw new CryptographicException("Signed suite manifest size is invalid.");
        SignedSuiteManifest envelope;
        try { envelope = JsonSerializer.Deserialize<SignedSuiteManifest>(envelopeBytes, Json)!; }
        catch (JsonException exception) { throw new CryptographicException("Signed suite manifest is malformed.", exception); }
        if (envelope is null || envelope.SchemaVersion is not (1 or 2)) throw new CryptographicException("Signed suite manifest is unsupported.");
        ValidateKeyId(envelope.KeyId);
        byte[] manifest;
        byte[] signature;
        try
        {
            manifest = Convert.FromBase64String(envelope.ManifestBase64);
            signature = Convert.FromBase64String(envelope.SignatureBase64);
        }
        catch (FormatException exception) { throw new CryptographicException("Signed suite manifest encoding is invalid.", exception); }
        if (manifest.Length is 0 or > 4 * 1024 * 1024 || signature.Length != (envelope.SchemaVersion == 1 ? 64 : 64 + 3309))
            throw new CryptographicException("Signed suite manifest payload is invalid.");
        byte[] digest = SHA256.HashData(manifest);
        byte[] supplied;
        try { supplied = Convert.FromHexString(envelope.ManifestSha256); }
        catch (FormatException exception) { throw new CryptographicException("Suite manifest digest is invalid.", exception); }
        if (supplied.Length != digest.Length || !CryptographicOperations.FixedTimeEquals(digest, supplied))
            throw new CryptographicException("Suite manifest digest does not match.");
        SuiteVerificationKey verificationKey = keyRing.Active(envelope.KeyId, now);
        PublicKey publicKey = PublicKey.Import(SignatureAlgorithm.Ed25519,
            verificationKey.PublicKey, KeyBlobFormat.RawPublicKey);
        byte[] signedBytes = Message(envelope.SchemaVersion, envelope.KeyId, manifest);
        if ((verificationKey.MlDsa65PublicKey is not null) != (envelope.SchemaVersion == 2)
            || !SignatureAlgorithm.Ed25519.Verify(publicKey, signedBytes, signature.AsSpan(0, 64)))
            throw new CryptographicException("Suite manifest signature is invalid.");
        if (verificationKey.MlDsa65PublicKey is { } raw)
        {
            if (!MLDsa.IsSupported || raw.Length != 1952)
                throw new CryptographicException("Suite ML-DSA-65 key is invalid or unsupported.");
            using MLDsa pq = MLDsa.ImportMLDsaPublicKey(MLDsaAlgorithm.MLDsa65, raw);
            if (!pq.VerifyData(signedBytes, signature.AsSpan(64)))
                throw new CryptographicException("Suite ML-DSA-65 signature is invalid.");
        }
        CertaelSuiteManifest decoded = CertaelSuiteManifestCodec.Decode(manifest, now);
        byte[] canonical = CertaelSuiteManifestCodec.Encode(decoded, now);
        if (!CryptographicOperations.FixedTimeEquals(manifest, canonical))
            throw new CryptographicException("Suite manifest payload is not canonically encoded.");
        return decoded;
    }

    public static byte[] Encode(SignedSuiteManifest manifest) =>
        JsonSerializer.SerializeToUtf8Bytes(manifest, Json);

    private static void ValidateKeyId(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 128
            || value.Any(character => !(char.IsAsciiLetterOrDigit(character)
                || character is '.' or '_' or '-')))
            throw new CryptographicException("Suite signing key ID is invalid.");
    }
}
