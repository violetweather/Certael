package io.github.violetweather.certael.server;

import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.security.GeneralSecurityException;
import java.security.KeyFactory;
import java.security.PublicKey;
import java.security.Signature;
import java.security.spec.X509EncodedKeySpec;
import java.util.Arrays;
import java.util.HexFormat;
import java.util.UUID;

/** Verifies canonical action envelopes against a trusted session binding. */
public final class EnvelopeVerifier {
    private static final byte[] DOMAIN = "certael.action.v1\0".getBytes(StandardCharsets.US_ASCII);
    // DER SubjectPublicKeyInfo prefix for a raw 32-byte Ed25519 key (RFC 8410).
    private static final byte[] ED25519_SPKI_PREFIX = HexFormat.of().parseHex("302a300506032b6570032100");

    private EnvelopeVerifier() { }

    /** A verified, still untrusted request. Validate {@code payload} against server-owned state. */
    public record VerifiedAction(
            UUID actionId, long sequence, String actionType, String requestSchema, int schemaVersion,
            int protocolMajor, long clientMonotonicMicros, byte[] payload, byte[] previousActionDigest,
            byte[] signedDigest, byte[] canonicalEnvelope) { }

    public static VerifiedAction verify(byte[] envelope, SessionBinding binding, int maximumPayloadBytes) {
        if (binding == null || binding.protocolMinimum() < 1
                || binding.protocolMaximum() < binding.protocolMinimum()
                || binding.bindingDigest() == null || binding.bindingDigest().length != 32
                || binding.ephemeralPublicKey() == null || binding.ephemeralPublicKey().length != 32
                || maximumPayloadBytes < 1 || maximumPayloadBytes > ActionEnvelope.MAXIMUM_PAYLOAD_BYTES)
            throw new EnvelopeException("Trusted session binding is invalid.");
        if (envelope == null || envelope.length == 0 || envelope.length > maximumPayloadBytes + 2048)
            throw new EnvelopeException("Envelope size is invalid.");
        ActionEnvelope decoded = ActionEnvelope.decode(envelope);
        if (!decoded.sessionId().equals(binding.sessionId())
                || !Arrays.equals(decoded.sessionBindingDigest(), binding.bindingDigest())
                || decoded.protocolMajor() < binding.protocolMinimum()
                || decoded.protocolMajor() > binding.protocolMaximum()
                || decoded.payload().length > maximumPayloadBytes)
            throw new EnvelopeException("Envelope is bound to another session.");
        byte[] signed = decoded.signedBytes();
        try {
            Signature verifier = Signature.getInstance("Ed25519");
            verifier.initVerify(publicKey(binding.ephemeralPublicKey()));
            verifier.update(DOMAIN);
            verifier.update(signed);
            if (!verifier.verify(decoded.possessionProof()))
                throw new EnvelopeException("Possession proof is invalid.");
        } catch (GeneralSecurityException exception) {
            throw new EnvelopeException("Possession proof is invalid.");
        }
        ByteBuffer id = ByteBuffer.wrap(decoded.actionId());
        return new VerifiedAction(new UUID(id.getLong(), id.getLong()), decoded.sequence(), decoded.actionType(),
                decoded.requestSchema(), decoded.schemaVersion(), decoded.protocolMajor(),
                decoded.clientMonotonicMicros(), decoded.payload(), decoded.previousActionDigest(),
                SessionBinding.sha256().digest(signed), envelope.clone());
    }

    private static PublicKey publicKey(byte[] raw) throws GeneralSecurityException {
        byte[] encoded = Arrays.copyOf(ED25519_SPKI_PREFIX, ED25519_SPKI_PREFIX.length + 32);
        System.arraycopy(raw, 0, encoded, ED25519_SPKI_PREFIX.length, 32);
        return KeyFactory.getInstance("Ed25519").generatePublic(new X509EncodedKeySpec(encoded));
    }
}
