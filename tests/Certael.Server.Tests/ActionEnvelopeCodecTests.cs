using Certael.Server.Actions;

namespace Certael.Server.Tests;

public sealed class ActionEnvelopeCodecTests
{
    private const string Identifiers = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789._-";

    [Fact]
    public void RoundTripsEveryFieldAtItsSizeBoundaries()
    {
        // Each value sits on a varint length boundary or a field size limit, so a
        // wrong size calculation in the encoder fails here.
        ulong[] sequences = [1, 127, 128, 16_383, 16_384, uint.MaxValue, (ulong)uint.MaxValue + 1, ulong.MaxValue];
        long[] monotonic = [0, 1, 127, 128, 123_456, long.MaxValue];
        int[] payloads = [0, 1, 127, 128, 16_383, 16_384, BinaryActionEnvelopeCodec.MaximumPayload];
        int[] identifierLengths = [1, 2, 127, 128];
        var random = new Random(0x5EED);

        foreach (ulong sequence in sequences)
        foreach (int payloadLength in payloads)
        {
            int idLength = identifierLengths[random.Next(identifierLengths.Length)];
            byte[] payload = Bytes(random, payloadLength);
            var action = new AuthorizedAction<byte[]>(Identifier(random, idLength), sequence, Guid.NewGuid(),
                Identifier(random, idLength), (uint)random.Next(1, int.MaxValue), DateTimeOffset.UnixEpoch,
                monotonic[random.Next(monotonic.Length)], payload, payload, Bytes(random, 32), Bytes(random, 64),
                1, 0, Identifier(random, idLength), Bytes(random, 32));

            byte[] encoded = BinaryActionEnvelopeCodec.Encode(action);
            byte[] signed = BinaryActionEnvelopeCodec.EncodeSigned(action);
            AuthorizedAction<byte[]> decoded = BinaryActionEnvelopeCodec.Decode(encoded, DateTimeOffset.UnixEpoch);

            // The signed bytes are the envelope without the trailing proof field
            // (one key byte, one length byte, 64 proof bytes).
            Assert.Equal(encoded.AsSpan(0, encoded.Length - 66).ToArray(), signed);
            Assert.Equal(action.SessionId, decoded.SessionId);
            Assert.Equal(action.Sequence, decoded.Sequence);
            Assert.Equal(action.ActionId, decoded.ActionId);
            Assert.Equal(action.ActionType, decoded.ActionType);
            Assert.Equal(action.RequestSchema, decoded.RequestSchema);
            Assert.Equal(action.SchemaVersion, decoded.SchemaVersion);
            Assert.Equal(action.ClientMonotonicMicros, decoded.ClientMonotonicMicros);
            Assert.Equal(payload, decoded.RawPayload.ToArray());
            Assert.Equal(action.PreviousDigest.ToArray(), decoded.PreviousDigest.ToArray());
            Assert.Equal(action.PossessionProof.ToArray(), decoded.PossessionProof.ToArray());
            Assert.Equal(action.SessionBindingDigest.ToArray(), decoded.SessionBindingDigest.ToArray());
            Assert.Equal(encoded, BinaryActionEnvelopeCodec.Encode(decoded));
        }
    }

    [Fact]
    public void RejectsEveryPaddedVarintInAValidEnvelope()
    {
        var action = new AuthorizedAction<byte[]>("session", 300, Guid.Parse("00112233-4455-6677-8899-aabbccddeeff"),
            "inventory.craft", 1, DateTimeOffset.UnixEpoch, 123_456, [1, 2, 3], new byte[] { 1, 2, 3 }, new byte[32],
            new byte[64], 1, 0, "example.Craft.v1", new byte[32]);
        byte[] encoded = BinaryActionEnvelopeCodec.Encode(action);

        // Offsets of the first byte of each varint: field keys, lengths, and values.
        int padded = 0;
        foreach (int offset in VarintOffsets(encoded))
        {
            int end = offset;
            while ((encoded[end] & 0x80) != 0) end++;
            // Re-encode the same number with one extra zero group.
            byte[] candidate = [.. encoded.AsSpan(0, end), (byte)(encoded[end] | 0x80), 0, .. encoded.AsSpan(end + 1)];
            ActionEnvelopeException error = Assert.Throws<ActionEnvelopeException>(
                () => BinaryActionEnvelopeCodec.Decode(candidate, DateTimeOffset.UnixEpoch));
            Assert.Equal("Non-minimal varint.", error.Message);
            padded++;
        }
        Assert.Equal(26, padded);
    }

    [Fact]
    public void RejectsInvalidFieldsBeforeWritingAnything()
    {
        var valid = new AuthorizedAction<byte[]>("session", 1, Guid.NewGuid(), "inventory.craft", 1,
            DateTimeOffset.UnixEpoch, 0, [], ReadOnlyMemory<byte>.Empty, new byte[32], new byte[64],
            1, 0, "example.Craft.v1", new byte[32]);

        AuthorizedAction<byte[]>[] invalid =
        [
            valid with { SessionId = "" },
            valid with { SessionId = new string('a', 129) },
            valid with { ActionType = "bad/type" },
            valid with { RequestSchema = "schéma" },
            valid with { SchemaVersion = 0 },
            valid with { ActionId = Guid.Empty },
            valid with { ClientMonotonicMicros = -1 },
            valid with { RawPayload = new byte[BinaryActionEnvelopeCodec.MaximumPayload + 1] },
            valid with { PreviousDigest = new byte[31] },
            valid with { SessionBindingDigest = new byte[33] },
            valid with { ProtocolMajor = 2 },
            valid with { ProtocolMinor = 1 },
        ];
        foreach (AuthorizedAction<byte[]> action in invalid)
        {
            Assert.Equal("Envelope field is invalid.",
                Assert.Throws<ActionEnvelopeException>(() => BinaryActionEnvelopeCodec.Encode(action)).Message);
            Assert.Equal("Envelope field is invalid.",
                Assert.Throws<ActionEnvelopeException>(() => BinaryActionEnvelopeCodec.EncodeSigned(action)).Message);
        }
        Assert.Equal("Proof must be 64 bytes.", Assert.Throws<ActionEnvelopeException>(
            () => BinaryActionEnvelopeCodec.Encode(valid with { PossessionProof = new byte[63] })).Message);
    }

    [Fact]
    public void SessionBindingDigestIsStableForShortLongAndNonAsciiValues()
    {
        byte[] key = new byte[32];
        var small = new SessionAuthorization("session-1", "tenant-a", "game-a", "production", "player:steam:1",
            "match-42", "server-eu-1", "build-7", DateTimeOffset.UnixEpoch, 1, 9, key);
        // More than 1024 bytes in total, with multi-byte UTF-8 text.
        var wide = new SessionAuthorization("s", "t", "g", "e", "joueur:éß漢字", "m", "srv", "b",
            DateTimeOffset.UnixEpoch, 1, 9, key, SigningKeyId: "key-2026", ProtectionProfileId: new string('p', 2000),
            ProtocolMinimum: 1, ProtocolMaximum: 3);

        Assert.Equal("ed6097b793e098fbb20fd7811e6813f5216a95de907664df22c928771b646d90",
            Convert.ToHexString(SessionBindingDigest.Compute(small)).ToLowerInvariant());
        Assert.Equal("833446cf760cf70e650c9f212594c4113f351a95ebf4896e5afcf7e935cc3a01",
            Convert.ToHexString(SessionBindingDigest.Compute(wide)).ToLowerInvariant());
    }

    private static IEnumerable<int> VarintOffsets(byte[] encoded)
    {
        int offset = 0;
        while (offset < encoded.Length)
        {
            yield return offset;
            int wire = encoded[offset] & 7;
            offset = SkipVarint(encoded, offset);
            yield return offset;
            if (wire == 0) { offset = SkipVarint(encoded, offset); continue; }
            int length = 0, shift = 0, cursor = offset;
            while (true)
            {
                byte current = encoded[cursor++];
                length |= (current & 0x7f) << shift; shift += 7;
                if ((current & 0x80) == 0) break;
            }
            offset = cursor + length;
        }
    }

    private static int SkipVarint(byte[] encoded, int offset)
    {
        while ((encoded[offset] & 0x80) != 0) offset++;
        return offset + 1;
    }

    private static byte[] Bytes(Random random, int length)
    {
        byte[] value = new byte[length];
        random.NextBytes(value);
        return value;
    }

    private static string Identifier(Random random, int length) =>
        string.Create(length, random, static (span, source) =>
        {
            for (int index = 0; index < span.Length; index++) span[index] = Identifiers[source.Next(Identifiers.Length)];
        });
}
