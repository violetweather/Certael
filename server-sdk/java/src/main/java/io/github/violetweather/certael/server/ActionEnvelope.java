package io.github.violetweather.certael.server;

import java.io.ByteArrayOutputStream;
import java.nio.charset.StandardCharsets;
import java.util.Arrays;

/** Canonical action envelope, protocol 1. Encoding and decoding are strict and byte-exact. */
public record ActionEnvelope(
        int protocolMajor, int protocolMinor, String sessionId, long sequence, byte[] actionId,
        String actionType, String requestSchema, int schemaVersion, byte[] sessionBindingDigest,
        long clientMonotonicMicros, byte[] payload, byte[] previousActionDigest, byte[] possessionProof) {

    public static final int PROTOCOL_MAJOR = 1;
    public static final int PROTOCOL_MINOR = 0;
    public static final int MAXIMUM_PAYLOAD_BYTES = 64 * 1024;
    static final int MAXIMUM_ENVELOPE_BYTES = MAXIMUM_PAYLOAD_BYTES + 2048;
    private static final int MAXIMUM_IDENTIFIER = 128;

    /** Fields 1-12: the bytes covered by the possession proof. */
    public byte[] signedBytes() {
        validate(false);
        var out = new ByteArrayOutputStream(192 + payload.length);
        fieldVarint(out, 1, Integer.toUnsignedLong(protocolMajor));
        fieldVarint(out, 2, Integer.toUnsignedLong(protocolMinor));
        fieldBytes(out, 3, sessionId.getBytes(StandardCharsets.US_ASCII));
        fieldVarint(out, 4, sequence);
        fieldBytes(out, 5, actionId);
        fieldBytes(out, 6, actionType.getBytes(StandardCharsets.US_ASCII));
        fieldBytes(out, 7, requestSchema.getBytes(StandardCharsets.US_ASCII));
        fieldVarint(out, 8, Integer.toUnsignedLong(schemaVersion));
        fieldBytes(out, 9, sessionBindingDigest);
        fieldVarint(out, 10, clientMonotonicMicros);
        fieldBytes(out, 11, payload);
        fieldBytes(out, 12, previousActionDigest);
        return out.toByteArray();
    }

    public byte[] encode() {
        validate(true);
        var out = new ByteArrayOutputStream();
        out.writeBytes(signedBytes());
        fieldBytes(out, 13, possessionProof);
        return out.toByteArray();
    }

    public static ActionEnvelope decode(byte[] input) {
        if (input == null || input.length == 0 || input.length > MAXIMUM_ENVELOPE_BYTES)
            throw new EnvelopeException("Envelope size is invalid.");
        var decoder = new Decoder(input);
        int major = decoder.uint32Field(1);
        int minor = decoder.uint32Field(2);
        String session = decoder.stringField(3);
        long sequence = decoder.varintField(4);
        byte[] actionId = decoder.bytesField(5, 16);
        String actionType = decoder.stringField(6);
        String schema = decoder.stringField(7);
        int schemaVersion = decoder.uint32Field(8);
        byte[] digest = decoder.bytesField(9, 32);
        long monotonic = decoder.varintField(10);
        if (monotonic < 0) throw new EnvelopeException("Monotonic time is invalid.");
        byte[] payload = decoder.bytesField(11, MAXIMUM_PAYLOAD_BYTES);
        byte[] previous = decoder.bytesField(12, 32);
        byte[] proof = decoder.bytesField(13, 64);
        if (!decoder.finished()) throw new EnvelopeException("Envelope has trailing data.");
        if (actionId.length != 16 || digest.length != 32 || previous.length != 32)
            throw new EnvelopeException("Envelope digests are invalid.");
        var envelope = new ActionEnvelope(major, minor, session, sequence, actionId, actionType, schema,
                schemaVersion, digest, monotonic, payload, previous, proof);
        envelope.validate(true);
        if (!Arrays.equals(envelope.encode(), input)) throw new EnvelopeException("Envelope is not canonical.");
        return envelope;
    }

    private void validate(boolean requireProof) {
        if (protocolMajor != PROTOCOL_MAJOR || Integer.compareUnsigned(protocolMinor, PROTOCOL_MINOR) > 0
                || !validIdentifier(sessionId) || !validIdentifier(actionType) || !validIdentifier(requestSchema)
                || schemaVersion == 0 || clientMonotonicMicros < 0 || payload == null
                || payload.length > MAXIMUM_PAYLOAD_BYTES || actionId == null || actionId.length != 16
                || sessionBindingDigest == null || sessionBindingDigest.length != 32
                || previousActionDigest == null || previousActionDigest.length != 32
                || (requireProof && (possessionProof == null || possessionProof.length != 64)))
            throw new EnvelopeException("Envelope fields are invalid.");
    }

    static boolean validIdentifier(String value) {
        if (value == null || value.isEmpty() || value.length() > MAXIMUM_IDENTIFIER) return false;
        for (int i = 0; i < value.length(); i++) {
            char c = value.charAt(i);
            boolean allowed = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')
                    || c == '.' || c == '_' || c == '-';
            if (!allowed) return false;
        }
        return true;
    }

    private static void fieldVarint(ByteArrayOutputStream out, int field, long value) {
        varint(out, (long) field << 3);
        varint(out, value);
    }

    private static void fieldBytes(ByteArrayOutputStream out, int field, byte[] value) {
        varint(out, ((long) field << 3) | 2);
        varint(out, value.length);
        out.writeBytes(value);
    }

    static void varint(ByteArrayOutputStream out, long value) {
        // Unsigned 64-bit varint.
        while (Long.compareUnsigned(value, 0x80) >= 0) {
            out.write((int) ((value & 0x7f) | 0x80));
            value >>>= 7;
        }
        out.write((int) value);
    }

    private static final class Decoder {
        private final byte[] input;
        private int offset;
        private int lastField;

        Decoder(byte[] input) { this.input = input; }

        boolean finished() { return offset == input.length; }

        private void key(int expected, int wire) {
            long key = readVarint();
            int field = (int) (key >>> 3);
            if (field != expected || field <= lastField || (key & 7) != wire)
                throw new EnvelopeException("Envelope field order is not canonical.");
            lastField = field;
        }

        long varintField(int expected) {
            key(expected, 0);
            return readVarint();
        }

        int uint32Field(int expected) {
            long value = varintField(expected);
            if (Long.compareUnsigned(value, 0xffffffffL) > 0) throw new EnvelopeException("Value exceeds uint32.");
            return (int) value;
        }

        byte[] bytesField(int expected, int maximum) {
            key(expected, 2);
            long length = readVarint();
            if (Long.compareUnsigned(length, maximum) > 0 || offset + length > input.length)
                throw new EnvelopeException("Envelope length is invalid.");
            byte[] value = Arrays.copyOfRange(input, offset, offset + (int) length);
            offset += (int) length;
            return value;
        }

        String stringField(int expected) {
            byte[] value = bytesField(expected, MAXIMUM_IDENTIFIER);
            for (byte b : value) if (b < 0) throw new EnvelopeException("Identifier is not ASCII.");
            return new String(value, StandardCharsets.US_ASCII);
        }

        long readVarint() {
            int start = offset;
            long value = 0;
            for (int shift = 0; shift <= 63; shift += 7) {
                if (offset >= input.length) throw new EnvelopeException("Envelope is truncated.");
                int b = input[offset++] & 0xff;
                if (shift == 63 && b > 1) throw new EnvelopeException("Varint overflows.");
                value |= (long) (b & 0x7f) << shift;
                if ((b & 0x80) == 0) {
                    var canonical = new ByteArrayOutputStream(10);
                    varint(canonical, value);
                    if (!Arrays.equals(canonical.toByteArray(), Arrays.copyOfRange(input, start, offset)))
                        throw new EnvelopeException("Varint is not minimal.");
                    return value;
                }
            }
            throw new EnvelopeException("Varint is too long.");
        }
    }
}
