using System.Buffers.Binary;
using System.Formats.Asn1;
using System.Formats.Cbor;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Certael.Server.Integrations;

namespace Certael.Server.Tests;

public sealed class AppleAppAttestTests
{
    private const string App = "TEAM123456.com.example.arena";
    private sealed class Store : IAppAttestStore
    {
        public AppAttestEnrollment? Key;
        private uint _counter;
        public ValueTask<AppAttestEnrollment?> ResolveAsync(string appId, string subject, byte[] challenge,
            bool development, CancellationToken cancellationToken) => ValueTask.FromResult(Key);
        public ValueTask<bool> AdvanceAsync(AppAttestEnrollment key, uint counter, CancellationToken cancellationToken)
        {
            lock (this)
            {
                if (counter <= _counter || key != Key) return ValueTask.FromResult(false);
                _counter = counter;
                return ValueTask.FromResult(true);
            }
        }
    }

    private static byte[] Extensions()
    {
        var w = new CborWriter();
        w.WriteStartMap(2);
        w.WriteTextString("apple_validation_category_01"); w.WriteInt32(4);
        w.WriteTextString("apple_bundle_version_01"); w.WriteTextString("57");
        w.WriteEndMap();
        return w.Encode();
    }

    private static CertificateRequest Cert(string name, ECDsa key, bool ca)
    {
        var req = new CertificateRequest("CN=" + name, key, HashAlgorithmName.SHA256);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(ca,false,0,true));
        return req;
    }

    [Fact]
    public async Task ValidatesSyntheticEnrollmentAndConsumesAnAssertionOnce()
    {
        var now = DateTimeOffset.UtcNow;
        using var authority = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var issuerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var device = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var root = Cert("Synthetic Root",authority,true).CreateSelfSigned(now.AddDays(-2),now.AddDays(10));
        using var issued = Cert("Synthetic Issuer",issuerKey,true).Create(root,now.AddDays(-1),now.AddDays(8),[1]);
        using var issuer = issued.CopyWithPrivateKey(issuerKey);
        var store = new Store();
        var verifier = new AppleAppAttestVerifier(App, root, store, TimeProvider.System,"57");
        var rp = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(App));
        byte[] keyId = SHA256.HashData(device.ExportSubjectPublicKeyInfo().AsSpan()[^65..]);
        var point = device.ExportParameters(false).Q;
        var cose = new CborWriter();
        cose.WriteStartMap(5);
        cose.WriteInt32(1); cose.WriteInt32(2);
        cose.WriteInt32(3); cose.WriteInt32(-7);
        cose.WriteInt32(-1); cose.WriteInt32(1);
        cose.WriteInt32(-2); cose.WriteByteString(point.X!);
        cose.WriteInt32(-3); cose.WriteByteString(point.Y!);
        cose.WriteEndMap();
        byte[] auth = [..rp, 0xc0, 0,0,0,0, .."appattest"u8, ..new byte[7], 0,32, ..keyId,
            ..cose.Encode(), ..Extensions()];
        byte[] enrollment = RandomNumberGenerator.GetBytes(32);
        var ext = new AsnWriter(AsnEncodingRules.DER);
        using (ext.PushSequence())
        using (ext.PushSequence(new Asn1Tag(TagClass.ContextSpecific,1,true)))
            ext.WriteOctetString(SHA256.HashData(auth.Concat(SHA256.HashData(enrollment)).ToArray()));
        var req = Cert("Synthetic Device",device,false);
        req.CertificateExtensions.Add(new X509Extension("1.2.840.113635.100.8.2",ext.Encode(),false));
        using var leaf = req.Create(issuer,now.AddHours(-1),now.AddHours(1),[2]);
        var w = new CborWriter();
        w.WriteStartMap(3);
        w.WriteTextString("fmt"); w.WriteTextString("apple-appattest");
        w.WriteTextString("authData"); w.WriteByteString(auth);
        w.WriteTextString("attStmt"); w.WriteStartMap(2);
        w.WriteTextString("x5c"); w.WriteStartArray(2);
        w.WriteByteString(leaf.RawData); w.WriteByteString(issuer.RawData); w.WriteEndArray();
        w.WriteTextString("receipt"); w.WriteByteString("synthetic"u8);
        w.WriteEndMap(); w.WriteEndMap();
        string id = Convert.ToBase64String(keyId);
        Assert.Throws<PlatformProofException>(() =>
            verifier.VerifyEnrollment("user",new byte[32],id,w.Encode()));
        store.Key = verifier.VerifyEnrollment("user",enrollment,id,w.Encode());
        byte[] challenge = RandomNumberGenerator.GetBytes(32);
        byte[] assertionData = [..rp, 0x80, 0,0,0,0, ..Extensions()];
        BinaryPrimitives.WriteUInt32BigEndian(assertionData.AsSpan(33), 1);
        var assertion = new CborWriter();
        assertion.WriteStartMap(2);
        assertion.WriteTextString("authenticatorData"); assertion.WriteByteString(assertionData);
        assertion.WriteTextString("signature");
        assertion.WriteByteString(device.SignData(assertionData.Concat(SHA256.HashData(challenge)).ToArray(),
            HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
        assertion.WriteEndMap();
        var pending = new PlatformProofRequest(verifier.Provider, App, "user",assertion.Encode(),challenge,now);
        var token = TestContext.Current.CancellationToken;
        var service = new PlatformProofService([], [verifier], new InMemoryPlatformProofReplayStore(TimeProvider.System), TimeProvider.System);
        var policy = new PlatformProofPolicy(verifier.Provider, PlatformProofKind.Attestation, PlatformProofRequirement.Required,
            TimeSpan.FromMinutes(2), App);
        Assert.False((await service.VerifyAsync(policy, pending with { ExpectedSubject = "other" }, token)).RequirementSatisfied);
        Assert.False((await service.VerifyAsync(policy, pending with { Nonce = new byte[32] }, token)).RequirementSatisfied);
        Assert.True((await service.VerifyAsync(policy,pending,token)).RequirementSatisfied);
        Assert.False((await service.VerifyAsync(policy,pending,token)).RequirementSatisfied);
    }
}
