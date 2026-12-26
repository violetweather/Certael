using System.Security.Cryptography;
using Certael.Server.Sessions;
using NSec.Cryptography;

namespace Certael.Server.Tests;

public sealed class BootstrapTicketTests
{
    [Fact]
    public async Task RotatePublicRingThenWithdrawRetiredKeyWithoutDroppingNewTickets()
    {
        using var oldKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var nextKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var player = Key.Create(SignatureAlgorithm.Ed25519);
        byte[] pub = player.PublicKey.Export(KeyBlobFormat.RawPublicKey);
        byte[] challenge = RandomNumberGenerator.GetBytes(32);
        var now = DateTimeOffset.UtcNow;
        var token = TestContext.Current.CancellationToken;
        BootstrapSigningKeyRing Readers(bool revoke) => new([
            new("prior", ECDsa.Create(oldKey.ExportParameters(false)), now.AddMinutes(-5), now.AddMinutes(2), revoke),
            new("next", ECDsa.Create(nextKey.ExportParameters(false)), now.AddMinutes(-1), now.AddMinutes(10))
        ], "next");
        async Task<bool> Redeem(BootstrapSigningKeyRing readers, ECDsa issuer, string keyId)
        {
            Guid id = Guid.NewGuid();
            var claims = new BootstrapTicketClaims("issuer", "aud", id, "tenant", "game", "prod",
                "player", "match", "host", "build", "ranked", pub, now, now, now.AddSeconds(60), 1, 1);
            var ticket = await new BootstrapTicketSigner(issuer, keyId).IssueAsync(claims, now, token);
            var validate = new BootstrapTicketValidator(readers, "issuer", "aud",
                new InMemoryTicketRedemptionStore(), TimeProvider.System);
            byte[] proof = SignatureAlgorithm.Ed25519.Sign(player,
                BootstrapTicketValidator.CreateRedemptionMessage(id, challenge));
            return (await validate.ValidateAndRedeemAsync(ticket, pub, challenge, proof, token)).Valid;
        }
        using var overlap = Readers(false);
        Assert.True(await Redeem(overlap, oldKey, "prior"));
        Assert.True(await Redeem(overlap, nextKey, "next"));
        using var retired = Readers(true);
        Assert.False(await Redeem(retired, oldKey, "prior"));
        Assert.True(await Redeem(retired, nextKey, "next"));
    }

    [Fact]
    public void ClaimsEncodingIsDeterministicAndRejectsTrailingFields()
    {
        var claims = new BootstrapTicketClaims("issuer", "audience",
            Guid.ParseExact("00112233445566778899aabbccddeeff", "N"), "tenant", "game", "prod",
            "player", "match", "server", "build", "competitive", new byte[32],
            DateTimeOffset.FromUnixTimeSeconds(1_700_000_000),
            DateTimeOffset.FromUnixTimeSeconds(1_700_000_000),
            DateTimeOffset.FromUnixTimeSeconds(1_700_000_060), 1, 1);
        byte[] first = BinaryBootstrapTicketClaimsCodec.Encode(claims);
        byte[] second = BinaryBootstrapTicketClaimsCodec.Encode(claims);
        Assert.Equal(first, second);
        BootstrapTicketClaims decoded = BinaryBootstrapTicketClaimsCodec.Decode(first);
        Assert.Equal(claims.TicketId, decoded.TicketId);
        Assert.Equal(claims.EphemeralPublicKey, decoded.EphemeralPublicKey);
        Assert.Equal(first, BinaryBootstrapTicketClaimsCodec.Encode(decoded));
        Assert.Throws<TicketClaimsException>(() =>
            BinaryBootstrapTicketClaimsCodec.Decode(first.Append((byte)0).ToArray()));
    }

    [Fact]
    public void MalformedTicketCorpusNeverEscapesAsAnUnexpectedException()
    {
        var random = new Random(0x71C4E7);
        for (int index = 0; index < 10_000; index++)
        {
            byte[] candidate = new byte[random.Next(0, 1024)];
            random.NextBytes(candidate);
            try { _ = BinaryBootstrapTicketClaimsCodec.Decode(candidate); }
            catch (TicketClaimsException) { }
        }
    }

    [Fact]
    public async Task TicketIsBoundAndSingleUse()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using Key ephemeralKey = Key.Create(SignatureAlgorithm.Ed25519,
            new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextArchiving });
        byte[] ephemeral = ephemeralKey.PublicKey.Export(KeyBlobFormat.RawPublicKey);
        var claims = new BootstrapTicketClaims("issuer", "audience", Guid.NewGuid(), "tenant", "game", "prod",
            "player", "match", "server", "build", "competitive", ephemeral, now, now, now.AddSeconds(60), 1, 1);
        var signer = new BootstrapTicketSigner(key, "key-1");
        SignedBootstrapTicket ticket = signer.Issue(claims, now);
        var validator = new BootstrapTicketValidator(key, "key-1", "issuer", "audience",
            new InMemoryTicketRedemptionStore(), TimeProvider.System);

        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        byte[] challenge = RandomNumberGenerator.GetBytes(32);
        byte[] signature = SignatureAlgorithm.Ed25519.Sign(ephemeralKey,
            BootstrapTicketValidator.CreateRedemptionMessage(claims.TicketId, challenge));
        TicketValidationResult wrongKey = await validator.ValidateAndRedeemAsync(ticket,
            RandomNumberGenerator.GetBytes(32), challenge, signature, cancellationToken);
        TicketValidationResult wrongProof = await validator.ValidateAndRedeemAsync(ticket,
            ephemeral, challenge, RandomNumberGenerator.GetBytes(64), cancellationToken);
        TicketValidationResult accepted = await validator.ValidateAndRedeemAsync(ticket,
            ephemeral, challenge, signature, cancellationToken);
        TicketValidationResult replay = await validator.ValidateAndRedeemAsync(ticket,
            ephemeral, challenge, signature, cancellationToken);

        Assert.False(wrongKey.Valid);
        Assert.False(wrongProof.Valid);
        Assert.True(accepted.Valid);
        Assert.False(replay.Valid);
        Assert.Equal("TICKET_ALREADY_REDEEMED", replay.PublicReason);
    }
}
