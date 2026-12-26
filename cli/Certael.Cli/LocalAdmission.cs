using Certael.Server.Actions;
using NSec.Cryptography;

internal static class LocalAdmission
{
    // Exercise the public SDK in isolation. Never submit game actions to a live operator.
    public static async Task<bool> CheckAsync()
    {
        var now = DateTimeOffset.UtcNow;
        using var key = Key.Create(SignatureAlgorithm.Ed25519);
        var session = new SessionAuthorization("check", "local", "test", "dev", "player",
            "match", "host", "build", now.AddMinutes(1), 1, 2, key.PublicKey.Export(KeyBlobFormat.RawPublicKey));
        var sessions = new InMemorySessionAuthorizationStore();
        await sessions.CreateAsync(session, CancellationToken.None);
        var verifier = new ActionAuthorizer(sessions, new InMemoryActionAdmissionStore(),
            new Ed25519ActionProofVerifier(), TimeProvider.System);
        byte[] payload = [1];
        var action = new AuthorizedAction<byte[]>(session.SessionId, 1, Guid.NewGuid(), "check.move", 1,
            now, 1, payload, payload, new byte[32], new byte[64], RequestSchema: "check.Move.v1",
            SessionBindingDigest: SessionBindingDigest.Compute(session));
        byte[] message = [.. "certael.action.v1\0"u8, .. BinaryActionEnvelopeCodec.EncodeSigned(action)];
        var proof = SignatureAlgorithm.Ed25519.Sign(key, message);
        var wire = BinaryActionEnvelopeCodec.Encode(action with { PossessionProof = proof });
        async Task<AuthorizationDecision> Check() => await verifier.AuthorizeAsync(
            BinaryActionEnvelopeCodec.Decode(wire, now), "check.move", "local", "test", "dev",
            "match", "host", "build", CancellationToken.None);
        wire[^1] ^= 1;
        if ((await Check()).Allowed) return false;
        wire[^1] ^= 1;
        return (await Check()).Allowed && (await Check()).PublicReason == "REPLAY_OR_REORDER";
    }
}
