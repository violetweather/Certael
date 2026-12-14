using System.Buffers.Binary;
using System.Formats.Asn1;
using System.Formats.Cbor;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Certael.Server.Integrations;

/// <summary>Store this only after consuming the subject-bound enrollment challenge and
/// independently validating the receipt. Keep production and development stores separate.</summary>
public sealed record AppAttestEnrollment(string AppId, string Subject, string KeyId,
    byte[] SubjectPublicKeyInfo, byte[] Receipt, bool Development);

/// <summary>Resolve the key selected by the server-side pending action. Atomically
/// advance only for the same active key, subject and environment and a greater counter.</summary>
public interface IAppAttestStore
{
    ValueTask<AppAttestEnrollment?> ResolveAsync(string appId, string subject, byte[] challenge,
        bool development, CancellationToken cancellationToken);
    ValueTask<bool> AdvanceAsync(AppAttestEnrollment key, uint counter, CancellationToken cancellationToken);
}

/// <summary>App Attest for a single Apple App ID. Supply Apple's independently trusted
/// App Attest root. The challenge must be random and bound to a single action on the server.</summary>
public sealed class AppleAppAttestVerifier : IPlatformAttestationVerifier
{
    public string Provider => "apple-app-attest";
    private readonly string _appId;
    private readonly byte[] _rpId;
    private readonly IAppAttestStore _store;
    private readonly TimeProvider _clock;
    private readonly bool _development;
    private readonly int _category;
    private readonly string _bundleVersion;
    private readonly bool _allowLegacy;
    private readonly X509Certificate2 _root;

    public AppleAppAttestVerifier(string appId, X509Certificate2 trustedRoot, IAppAttestStore store,
        TimeProvider clock, string bundleVersion, int category = 4, bool development = false,
        bool allowLegacyWithoutExtensions = false)
    {
        if (!PlatformProofService.Identifier(appId) || !appId.Contains('.')
            || !PlatformProofService.Identifier(bundleVersion)
            || (development ? category != 3 : category is not (2 or 4 or 5 or 6)))
            throw new ArgumentException("Invalid App Attest settings.");
        _appId = appId;
        _root = trustedRoot;
        _rpId = SHA256.HashData(Encoding.UTF8.GetBytes(appId));
        _clock = clock;
        _store = store;
        _bundleVersion = bundleVersion;
        _category = category;
        _development = development;
        _allowLegacy = allowLegacyWithoutExtensions;
    }

    private static void Check(bool ok)
    {
        if (!ok) throw new PlatformProofException("App Attest evidence did not verify.");
    }

    private static Dictionary<string, ReadOnlyMemory<byte>> Map(ReadOnlyMemory<byte> bytes)
    {
        var reader = new CborReader(bytes, CborConformanceMode.Strict);
        int? size = reader.ReadStartMap();
        Check(size is >= 1 and <= 16);
        var result = new Dictionary<string, ReadOnlyMemory<byte>>(StringComparer.Ordinal);
        for (int i = 0; i < size; ++i)
            Check(result.TryAdd(reader.ReadTextString(), reader.ReadEncodedValue()));
        reader.ReadEndMap();
        Check(reader.BytesRemaining == 0);
        return result;
    }

    private static byte[] Nonce(byte[] auth, byte[] challenge)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(auth);
        hash.AppendData(SHA256.HashData(challenge));
        return hash.GetHashAndReset();
    }

    private void Extensions(byte[] data, int start)
    {
        if ((data[32] & 0x80) == 0)
        {
            Check(_allowLegacy && data.Length == start);
            return;
        }
        var fields = Map(data.AsMemory(start));
        Check(new CborReader(fields["apple_validation_category_01"]).ReadInt32() == _category);
        Check(new CborReader(fields["apple_bundle_version_01"]).ReadTextString() == _bundleVersion);
    }

    private static void PublicPoint(byte[] auth, ECParameters key)
    {
        var reader = new CborReader(auth.AsMemory(87), CborConformanceMode.Strict, allowMultipleRootLevelValues:true);
        Check(reader.ReadStartMap() == 5);
        for (int i = 0; i < 5; i++)
        {
            Check(reader.ReadInt32() switch
            {
                1 => reader.ReadInt32() == 2,
                3 => reader.ReadInt32() == -7,
                -1 => reader.ReadInt32() == 1,
                -2 => reader.ReadByteString().AsSpan().SequenceEqual(key.Q.X),
                -3 => reader.ReadByteString().AsSpan().SequenceEqual(key.Q.Y),
                _ => false
            });
        }
        reader.ReadEndMap();
        Check(auth.Length - reader.BytesRemaining == 164);
    }

    /// <summary>Verifies the registration and returns public material for the enrollment
    /// transaction. The caller validates freshness, receipt and unique ownership before saving.</summary>
    public AppAttestEnrollment VerifyEnrollment(string subject, byte[] challenge, string keyId, byte[] evidence)
    {
        Check(PlatformProofService.Identifier(subject) && challenge.Length == 32 && keyId.Length == 44
            && evidence.Length is > 0 and <= 65536);
        var body = Map(evidence);
        Check(new CborReader(body["fmt"]).ReadTextString() == "apple-appattest");
        var statement = Map(body["attStmt"]);
        var array = new CborReader(statement["x5c"]);
        Check(array.ReadStartArray() == 2);
        using var leaf = X509CertificateLoader.LoadCertificate(array.ReadByteString());
        using var intermediate = X509CertificateLoader.LoadCertificate(array.ReadByteString());
        array.ReadEndArray();
        using var chain = new X509Chain();
        var policy = chain.ChainPolicy;
        policy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        policy.CustomTrustStore.Add(_root);
        policy.ExtraStore.Add(intermediate);
        policy.DisableCertificateDownloads = true;
        policy.VerificationTime = _clock.GetUtcNow().UtcDateTime;
        policy.RevocationMode = X509RevocationMode.NoCheck;
        Check(chain.Build(leaf) && chain.ChainElements.Count == 3
            && chain.ChainElements[1].Certificate.RawData.AsSpan().SequenceEqual(intermediate.RawData)
            && chain.ChainElements[2].Certificate.RawData.AsSpan().SequenceEqual(_root.RawData));
        var auth = new CborReader(body["authData"]).ReadByteString();
        Check(auth.Length is >= 164 and <= 4096 && auth.AsSpan(0,32).SequenceEqual(_rpId)
            && (auth[32] & 0x40) != 0 && BinaryPrimitives.ReadUInt32BigEndian(auth.AsSpan(33)) == 0
            && auth.AsSpan(37,16).SequenceEqual(_development ? "appattestdevelop"u8 : "appattest\0\0\0\0\0\0\0"u8)
            && BinaryPrimitives.ReadUInt16BigEndian(auth.AsSpan(53)) == 32);
        var extension = leaf.Extensions["1.2.840.113635.100.8.2"]
            ?? throw new PlatformProofException("Missing App Attest nonce.");
        var encoded = new AsnReader(extension.RawData, AsnEncodingRules.DER);
        var seq = encoded.ReadSequence();
        var tagged = seq.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 1, true));
        Check(CryptographicOperations.FixedTimeEquals(Nonce(auth,challenge), tagged.ReadOctetString()));
        tagged.ThrowIfNotEmpty();
        seq.ThrowIfNotEmpty();
        encoded.ThrowIfNotEmpty();
        using var pub = leaf.GetECDsaPublicKey() ?? throw new PlatformProofException("Expected P-256.");
        var parameters = pub.ExportParameters(false);
        Check(parameters.Curve.Oid.Value == "1.2.840.10045.3.1.7");
        var identifier = SHA256.HashData(pub.ExportSubjectPublicKeyInfo().AsSpan()[^65..]);
        Check(Convert.ToBase64String(identifier) == keyId && auth.AsSpan(55,32).SequenceEqual(identifier));
        PublicPoint(auth,parameters);
        Extensions(auth,164);
        var receipt = new CborReader(statement["receipt"]).ReadByteString();
        Check(receipt.Length > 0);
        return new(_appId,subject,keyId,pub.ExportSubjectPublicKeyInfo(),receipt,_development);
    }

    public async ValueTask<NormalizedPlatformProof> VerifyAttestationAsync(PlatformProofRequest request,
        CancellationToken cancellationToken = default)
    {
        var now = _clock.GetUtcNow();
        NormalizedPlatformProof Result(bool ok) => new(PlatformProofKind.Attestation, Provider,
            request.ExpectedSubject, _appId, request.IssuedAt, now, SHA256.HashData(request.Nonce),
            SHA256.HashData(request.Assertion), ok ? PlatformProofTrust.Verified : PlatformProofTrust.Advisory,
            ok ? "VERIFIED" : "APPLE_ASSERTION_UNCONFIRMED");
        if (request.Provider != Provider || request.ApplicationId != _appId
            || request.Nonce is not { Length: 32 } || !PlatformProofService.Identifier(request.ExpectedSubject)
            || request.Assertion is not { Length: > 0 and <= 8192 })
            throw new PlatformProofException("Invalid App Attest request.");
        if (request.IssuedAt > now || now - request.IssuedAt > TimeSpan.FromMinutes(10)) return Result(false);
        var key = await _store.ResolveAsync(_appId, request.ExpectedSubject, request.Nonce, _development, cancellationToken);
        if (key is null || key.AppId != _appId || key.Subject != request.ExpectedSubject
            || key.Development != _development) return Result(false);
        uint counter;
        try
        {
            var body = Map(request.Assertion);
            var auth = new CborReader(body["authenticatorData"]).ReadByteString();
            var signature = new CborReader(body["signature"]).ReadByteString();
            Check(auth.Length >= 37 && auth.AsSpan(0,32).SequenceEqual(_rpId) && (auth[32] & 0x40) == 0);
            Extensions(auth,37);
            counter = BinaryPrimitives.ReadUInt32BigEndian(auth.AsSpan(33));
            using var pub = ECDsa.Create();
            pub.ImportSubjectPublicKeyInfo(key.SubjectPublicKeyInfo, out int length);
            Check(counter > 0 && length == key.SubjectPublicKeyInfo.Length
                && pub.ExportParameters(false).Curve.Oid.Value == "1.2.840.10045.3.1.7"
                && pub.VerifyHash(Nonce(auth,request.Nonce), signature, DSASignatureFormat.Rfc3279DerSequence));
        }
        catch (Exception ex) when (ex is PlatformProofException or CborContentException or InvalidOperationException
            or CryptographicException or KeyNotFoundException or ArgumentException or OverflowException)
        { return Result(false); }
        return Result(await _store.AdvanceAsync(key,counter,cancellationToken));
    }
}
