using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Certael.Server.Cryptography;

/// <summary>
/// Hybrid post-quantum signatures: an ECDSA signature and an ML-DSA (FIPS 204) signature
/// over the same domain-separated message. A forger must break both algorithms.
/// </summary>
/// <remarks>
/// Encoding: one version byte (1), the ECDSA signature length as a big-endian 16-bit
/// integer, the IEEE P1363 ECDSA signature, then the ML-DSA signature.
/// Both halves sign <c>"certael.hybrid.v1\0" || message</c>, so the ECDSA half of a hybrid
/// signature is never a valid classical-only signature. A key with an ML-DSA half accepts
/// only hybrid signatures, so removing the post-quantum half makes verification fail.
/// A key without an ML-DSA half keeps the original classical-only format.
/// </remarks>
public static class HybridSignature
{
    public const byte FormatVersion = 1;
    private const int HeaderLength = 3;
    private const int MaximumClassicalLength = 256;

    /// <summary>
    /// The longest hybrid signature this format allows: header, a 256-byte ECDSA signature,
    /// and a 4,627-byte ML-DSA-87 signature.
    /// </summary>
    public const int MaximumLength = HeaderLength + MaximumClassicalLength + 4627;

    /// <summary>True when the platform crypto library implements ML-DSA.</summary>
    public static bool IsSupported => MLDsa.IsSupported;

    private static ReadOnlySpan<byte> Domain => "certael.hybrid.v1\0"u8;

    /// <summary>ML-DSA-65 (NIST category 3) and ML-DSA-87 (category 5) are accepted.</summary>
    public static bool IsAllowedAlgorithm(MLDsaAlgorithm algorithm) =>
        algorithm.Name == MLDsaAlgorithm.MLDsa65.Name || algorithm.Name == MLDsaAlgorithm.MLDsa87.Name;

    /// <summary>
    /// Signs <paramref name="message"/>. Without a post-quantum key the result is a plain
    /// ECDSA P1363 signature over the message, exactly as before hybrid signing existed.
    /// </summary>
    public static byte[] Sign(ECDsa classical, MLDsa? postQuantum, ReadOnlySpan<byte> message)
    {
        ArgumentNullException.ThrowIfNull(classical);
        if (postQuantum is null) return classical.SignData(message, HashAlgorithmName.SHA256);
        if (!IsAllowedAlgorithm(postQuantum.Algorithm))
            throw new CryptographicException("The ML-DSA parameter set is not allowed.");

        byte[] bound = Bind(message);
        byte[] classicalSignature = classical.SignData(bound, HashAlgorithmName.SHA256);
        return Combine(classicalSignature, postQuantum, bound);
    }

    internal static byte[] Combine(byte[] classicalSignature, MLDsa postQuantum, byte[] bound)
    {
        if (!IsAllowedAlgorithm(postQuantum.Algorithm))
            throw new CryptographicException("The ML-DSA parameter set is not allowed.");
        if (classicalSignature.Length is < 1 or > MaximumClassicalLength)
            throw new CryptographicException("The ECDSA signature length is invalid.");
        byte[] postQuantumSignature = postQuantum.SignData(bound);

        byte[] result = new byte[HeaderLength + classicalSignature.Length + postQuantumSignature.Length];
        result[0] = FormatVersion;
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(1), (ushort)classicalSignature.Length);
        classicalSignature.CopyTo(result, HeaderLength);
        postQuantumSignature.CopyTo(result, HeaderLength + classicalSignature.Length);
        return result;
    }

    /// <summary>
    /// Verifies a signature made by <see cref="Sign"/>. With a post-quantum key, both halves
    /// must be present and valid. Without one, only a classical-only signature verifies.
    /// </summary>
    public static bool Verify(ECDsa classical, MLDsa? postQuantum, ReadOnlySpan<byte> message,
        ReadOnlySpan<byte> signature)
    {
        ArgumentNullException.ThrowIfNull(classical);
        try
        {
            if (postQuantum is null)
                return signature.Length <= MaximumClassicalLength
                    && classical.VerifyData(message, signature, HashAlgorithmName.SHA256);
            if (!IsAllowedAlgorithm(postQuantum.Algorithm)
                || signature.Length < HeaderLength || signature[0] != FormatVersion)
                return false;
            int classicalLength = BinaryPrimitives.ReadUInt16BigEndian(signature[1..]);
            int postQuantumLength = postQuantum.Algorithm.SignatureSizeInBytes;
            if (classicalLength is < 1 or > MaximumClassicalLength
                || signature.Length != HeaderLength + classicalLength + postQuantumLength)
                return false;

            byte[] bound = Bind(message);
            // Evaluate both halves so timing does not reveal which one failed.
            bool classicalValid = classical.VerifyData(bound,
                signature.Slice(HeaderLength, classicalLength), HashAlgorithmName.SHA256);
            bool postQuantumValid = postQuantum.VerifyData(bound,
                signature[(HeaderLength + classicalLength)..]);
            return classicalValid & postQuantumValid;
        }
        catch (CryptographicException) { return false; }
    }

    /// <summary>
    /// Signs a SHA-256 digest. Without a post-quantum key this is <see cref="ECDsa.SignHash(byte[])"/>
    /// over the digest, the original format of digest-signed artifacts.
    /// </summary>
    public static byte[] SignDigest(ECDsa classical, MLDsa? postQuantum, ReadOnlySpan<byte> digest)
    {
        ArgumentNullException.ThrowIfNull(classical);
        return postQuantum is null ? classical.SignHash(digest) : Sign(classical, postQuantum, digest);
    }

    /// <summary>Verifies a signature made by <see cref="SignDigest"/>.</summary>
    public static bool VerifyDigest(ECDsa classical, MLDsa? postQuantum, ReadOnlySpan<byte> digest,
        ReadOnlySpan<byte> signature)
    {
        ArgumentNullException.ThrowIfNull(classical);
        if (postQuantum is not null) return Verify(classical, postQuantum, digest, signature);
        try { return signature.Length <= MaximumClassicalLength && classical.VerifyHash(digest, signature); }
        catch (CryptographicException) { return false; }
    }

    /// <summary>The ML-DSA key registered for <paramref name="keyId"/>, if any.</summary>
    public static MLDsa? PostQuantumKey(IReadOnlyDictionary<string, MLDsa>? keys, string keyId) =>
        keys is not null && keys.TryGetValue(keyId, out MLDsa? key) ? key : null;

    // .NET 10 marks ML-DSA PKCS#8 and SubjectPublicKeyInfo as preview APIs, so key files
    // carry the FIPS 204 raw forms: the 32-byte private seed or the raw public key.
    private const string SeedLabelSuffix = " PRIVATE SEED";
    private const string PublicLabelSuffix = " PUBLIC KEY";
    private const string LabelPrefix = "CERTAEL ";

    /// <summary>
    /// Loads an ML-DSA key from a <c>CERTAEL ML-DSA-65 PRIVATE SEED</c> or
    /// <c>CERTAEL ML-DSA-65 PUBLIC KEY</c> PEM block (or the ML-DSA-87 equivalents).
    /// </summary>
    public static MLDsa ImportPostQuantumKey(string pem)
    {
        ArgumentNullException.ThrowIfNull(pem);
        if (!PemEncoding.TryFind(pem, out PemFields fields))
            throw new CryptographicException("The ML-DSA key file has no PEM block.");
        string label = pem[fields.Label].ToString();
        byte[] data = Convert.FromBase64String(pem[fields.Base64Data].ToString());
        try
        {
            foreach (MLDsaAlgorithm algorithm in new[] { MLDsaAlgorithm.MLDsa65, MLDsaAlgorithm.MLDsa87 })
            {
                if (label == LabelPrefix + algorithm.Name + SeedLabelSuffix
                    && data.Length == algorithm.PrivateSeedSizeInBytes)
                    return MLDsa.ImportMLDsaPrivateSeed(algorithm, data);
                if (label == LabelPrefix + algorithm.Name + PublicLabelSuffix
                    && data.Length == algorithm.PublicKeySizeInBytes)
                    return MLDsa.ImportMLDsaPublicKey(algorithm, data);
            }
        }
        finally { CryptographicOperations.ZeroMemory(data); }
        throw new CryptographicException(
            "The key file must hold a CERTAEL ML-DSA-65 or ML-DSA-87 PRIVATE SEED or PUBLIC KEY block.");
    }

    /// <summary>
    /// Loads an ML-DSA key file, or returns null when <paramref name="path"/> is empty.
    /// Fails when a key is configured but the platform has no ML-DSA support.
    /// </summary>
    public static MLDsa? LoadKeyFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (!IsSupported)
            throw new PlatformNotSupportedException(
                "A post-quantum key is configured, but this platform has no ML-DSA support. "
                + "Use Windows 11, Windows Server 2025, or Linux with OpenSSL 3.5 or later.");
        var info = new FileInfo(path);
        if (!info.Exists || info.LinkTarget is not null || info.Length is < 1 or > 64 * 1024)
            throw new CryptographicException("The ML-DSA key file is missing or invalid.");
        return ImportPostQuantumKey(File.ReadAllText(info.FullName));
    }

    /// <summary>Imports a raw FIPS 204 ML-DSA-65 or ML-DSA-87 public key; the length selects the set.</summary>
    public static MLDsa ImportPublicKey(ReadOnlySpan<byte> publicKey)
    {
        if (!IsSupported) throw new PlatformNotSupportedException("This platform has no ML-DSA support.");
        foreach (MLDsaAlgorithm algorithm in new[] { MLDsaAlgorithm.MLDsa65, MLDsaAlgorithm.MLDsa87 })
            if (publicKey.Length == algorithm.PublicKeySizeInBytes)
                return MLDsa.ImportMLDsaPublicKey(algorithm, publicKey);
        throw new CryptographicException("The ML-DSA public key length is invalid.");
    }

    /// <summary>Writes the private seed of <paramref name="key"/> as PEM. Keep the result secret.</summary>
    public static string ExportPrivateSeedPem(MLDsa key)
    {
        byte[] seed = key.ExportMLDsaPrivateSeed();
        try { return PemEncoding.WriteString(LabelPrefix + key.Algorithm.Name + SeedLabelSuffix, seed); }
        finally { CryptographicOperations.ZeroMemory(seed); }
    }

    /// <summary>Writes the public key of <paramref name="key"/> as PEM.</summary>
    public static string ExportPublicKeyPem(MLDsa key) =>
        PemEncoding.WriteString(LabelPrefix + key.Algorithm.Name + PublicLabelSuffix,
            key.ExportMLDsaPublicKey());

    internal static byte[] Bind(ReadOnlySpan<byte> message)
    {
        byte[] bound = new byte[Domain.Length + message.Length];
        Domain.CopyTo(bound);
        message.CopyTo(bound.AsSpan(Domain.Length));
        return bound;
    }
}
