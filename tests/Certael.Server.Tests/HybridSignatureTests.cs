using System.Security.Cryptography;
using Certael.Server.Cryptography;
using Certael.Server.Sessions;
using NSec.Cryptography;

namespace Certael.Server.Tests;

public sealed class HybridSignatureTests
{
    private static readonly byte[] Message = "certael hybrid test message"u8.ToArray();

    private static void RequireMLDsa() =>
        Assert.SkipUnless(HybridSignature.IsSupported, "This platform has no ML-DSA support.");

    [Fact]
    public void HybridSignatureVerifiesOnlyWithBothHalves()
    {
        RequireMLDsa();
        using ECDsa classical = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using MLDsa postQuantum = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa65);
        byte[] signature = HybridSignature.Sign(classical, postQuantum, Message);

        Assert.Equal(HybridSignature.FormatVersion, signature[0]);
        Assert.Equal(3 + 64 + MLDsaAlgorithm.MLDsa65.SignatureSizeInBytes, signature.Length);
        Assert.True(HybridSignature.Verify(classical, postQuantum, Message, signature));

        // A different message, or a flipped bit in either half, fails.
        Assert.False(HybridSignature.Verify(classical, postQuantum, "other"u8, signature));
        byte[] badClassical = (byte[])signature.Clone(); badClassical[10] ^= 1;
        Assert.False(HybridSignature.Verify(classical, postQuantum, Message, badClassical));
        byte[] badPostQuantum = (byte[])signature.Clone(); badPostQuantum[^1] ^= 1;
        Assert.False(HybridSignature.Verify(classical, postQuantum, Message, badPostQuantum));

        // Truncated, padded, or wrong-version encodings fail.
        Assert.False(HybridSignature.Verify(classical, postQuantum, Message, signature[..^1]));
        Assert.False(HybridSignature.Verify(classical, postQuantum, Message, [.. signature, 0]));
        byte[] wrongVersion = (byte[])signature.Clone(); wrongVersion[0] = 2;
        Assert.False(HybridSignature.Verify(classical, postQuantum, Message, wrongVersion));
    }

    [Fact]
    public void PostQuantumHalfCannotBeStrippedOrReplaced()
    {
        RequireMLDsa();
        using ECDsa classical = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using MLDsa postQuantum = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa65);
        using MLDsa otherPostQuantum = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa65);
        byte[] hybrid = HybridSignature.Sign(classical, postQuantum, Message);

        // A classical-only signature never satisfies a hybrid key (downgrade).
        byte[] classicalOnly = classical.SignData(Message, HashAlgorithmName.SHA256);
        Assert.False(HybridSignature.Verify(classical, postQuantum, Message, classicalOnly));

        // The ECDSA half of a hybrid signature is not a valid classical-only signature.
        byte[] strippedHalf = hybrid[3..(3 + 64)];
        Assert.False(HybridSignature.Verify(classical, null, Message, strippedHalf));

        // A hybrid signature does not verify against a different ML-DSA key.
        Assert.False(HybridSignature.Verify(classical, otherPostQuantum, Message, hybrid));
        // Nor does a hybrid signature verify for a classical-only key.
        Assert.False(HybridSignature.Verify(classical, null, Message, hybrid));
    }

    [Fact]
    public void ClassicalOnlyKeysKeepTheOriginalFormat()
    {
        using ECDsa classical = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        byte[] signature = HybridSignature.Sign(classical, null, Message);
        Assert.True(classical.VerifyData(Message, signature, HashAlgorithmName.SHA256));
        Assert.True(HybridSignature.Verify(classical, null, Message, signature));
    }

    [Fact]
    public void KeyFilesRoundTripAndRejectOtherFormats()
    {
        RequireMLDsa();
        using MLDsa key = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa65);
        string privatePem = HybridSignature.ExportPrivateSeedPem(key);
        string publicPem = HybridSignature.ExportPublicKeyPem(key);
        Assert.Contains("CERTAEL ML-DSA-65 PRIVATE SEED", privatePem);
        Assert.Contains("CERTAEL ML-DSA-65 PUBLIC KEY", publicPem);

        using MLDsa restored = HybridSignature.ImportPostQuantumKey(privatePem);
        using MLDsa verifier = HybridSignature.ImportPostQuantumKey(publicPem);
        using ECDsa classical = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        byte[] signature = HybridSignature.Sign(classical, restored, Message);
        Assert.True(HybridSignature.Verify(classical, verifier, Message, signature));

        using ECDsa ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.ThrowsAny<CryptographicException>(() =>
            HybridSignature.ImportPostQuantumKey(ec.ExportECPrivateKeyPem()));
        string wrongLength = PemEncoding.WriteString("CERTAEL ML-DSA-65 PRIVATE SEED", new byte[31]);
        Assert.ThrowsAny<CryptographicException>(() => HybridSignature.ImportPostQuantumKey(wrongLength));
        Assert.ThrowsAny<CryptographicException>(() => HybridSignature.ImportPostQuantumKey("not a key"));
    }

    [Fact]
    public async Task HybridTicketKeysIssueAndRedeemHybridTickets()
    {
        RequireMLDsa();
        using ECDsa classical = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using MLDsa postQuantum = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa65);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var hybridKey = new BootstrapSigningKey("hybrid", classical, now.AddHours(-1), now.AddHours(1),
            PostQuantumKey: postQuantum);
        using Key ephemeralKey = Key.Create(SignatureAlgorithm.Ed25519);
        byte[] ephemeral = ephemeralKey.PublicKey.Export(KeyBlobFormat.RawPublicKey);
        var claims = new BootstrapTicketClaims("issuer", "audience", Guid.NewGuid(), "tenant", "game",
            "prod", "player", "match", "server", "build", "competitive", ephemeral, now, now,
            now.AddSeconds(60), 1, 1);

        // Keys are owned and disposed by the test, so the rings are not disposed here.
        var ring = new BootstrapSigningKeyRing([hybridKey], "hybrid");
        SignedBootstrapTicket ticket = new BootstrapTicketSigner(ring).Issue(claims, now);
        Assert.True(ticket.Signature.Length > 3000);

        byte[] challenge = RandomNumberGenerator.GetBytes(32);
        byte[] proof = SignatureAlgorithm.Ed25519.Sign(ephemeralKey,
            BootstrapTicketValidator.CreateRedemptionMessage(claims.TicketId, challenge));
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        // A legacy ECDSA signature over the same claims is a downgrade and is rejected.
        var downgraded = ticket with
        {
            Signature = classical.SignData(BootstrapTicketSigner.CreateSigningMessage(ticket.Claims),
                HashAlgorithmName.SHA256)
        };
        var validator = new BootstrapTicketValidator(ring, "issuer", "audience",
            new InMemoryTicketRedemptionStore(), TimeProvider.System);
        TicketValidationResult rejected = await validator.ValidateAndRedeemAsync(downgraded,
            ephemeral, challenge, proof, cancellationToken);
        Assert.False(rejected.Valid);
        Assert.Equal("INVALID_SIGNATURE", rejected.PublicReason);

        TicketValidationResult accepted = await validator.ValidateAndRedeemAsync(ticket,
            ephemeral, challenge, proof, cancellationToken);
        Assert.True(accepted.Valid);
    }
}
