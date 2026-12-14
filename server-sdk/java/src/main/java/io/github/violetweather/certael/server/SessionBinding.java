package io.github.violetweather.certael.server;

import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.time.Instant;

/** Server-owned session binding loaded from your session store. Never accept these fields from a client. */
public record SessionBinding(
        String tenantId, String gameId, String environmentId, String sessionId, String playerSubject,
        String serverId, String matchId, String buildId, String protectionProfileId, String signingKeyId,
        byte[] bindingDigest, byte[] ephemeralPublicKey, int protocolMinimum, int protocolMaximum,
        long minimumSequence, long maximumSequence, Instant expiresAt) {

    /**
     * SHA-256 over each identity field as a big-endian uint64 length plus UTF-8 bytes, then the
     * protocol range as two big-endian uint32 values. Matches every other Certael SDK byte for byte.
     */
    public byte[] computeDigest() {
        MessageDigest hash = sha256();
        for (String value : new String[] {sessionId, tenantId, gameId, environmentId, playerSubject, matchId,
                serverId, buildId, protectionProfileId, signingKeyId}) {
            byte[] bytes = value.getBytes(StandardCharsets.UTF_8);
            hash.update(ByteBuffer.allocate(8).putLong(bytes.length).array());
            hash.update(bytes);
        }
        hash.update(ByteBuffer.allocate(8).putInt(protocolMinimum).putInt(protocolMaximum).array());
        return hash.digest();
    }

    /** SHA-256 over each part as a big-endian uint32 length plus bytes. */
    public static byte[] replayDigest(byte[]... parts) {
        MessageDigest hash = sha256();
        for (byte[] part : parts) {
            hash.update(ByteBuffer.allocate(4).putInt(part.length).array());
            hash.update(part);
        }
        return hash.digest();
    }

    static MessageDigest sha256() {
        try {
            return MessageDigest.getInstance("SHA-256");
        } catch (NoSuchAlgorithmException exception) {
            throw new IllegalStateException("SHA-256 is unavailable.", exception);
        }
    }
}
