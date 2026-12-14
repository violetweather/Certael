using System.Diagnostics;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Certael.Server.Actions;

/// <summary>Strict canonical Protobuf-wire codec for Certael protocol v1.</summary>
public static class BinaryActionEnvelopeCodec
{
    public const uint ProtocolMajor = 1;
    public const uint ProtocolMinor = 0;
    public const int MaximumPayload = 64 * 1024;
    public const int MaximumEnvelope = MaximumPayload + 2048;

    private const int ProofLength = 64;
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static byte[] Encode<T>(AuthorizedAction<T> action)
    {
        if (action.PossessionProof.Length != ProofLength) throw new ActionEnvelopeException("Proof must be 64 bytes.");
        Validate(action);
        byte[] result = new byte[SignedSize(action) + BytesFieldSize(ProofLength)];
        int offset = WriteSigned(result, 0, action);
        offset = WriteBytes(result, offset, 13, action.PossessionProof.Span);
        Debug.Assert(offset == result.Length);
        return result;
    }

    public static byte[] EncodeSigned<T>(AuthorizedAction<T> action) => EncodeSigned(action, default);

    /// <summary>Encodes the signed fields after <paramref name="prefix"/> in one buffer.</summary>
    internal static byte[] EncodeSigned<T>(AuthorizedAction<T> action, ReadOnlySpan<byte> prefix)
    {
        Validate(action);
        byte[] result = new byte[prefix.Length + SignedSize(action)];
        prefix.CopyTo(result);
        int offset = WriteSigned(result, prefix.Length, action);
        Debug.Assert(offset == result.Length);
        return result;
    }

    public static AuthorizedAction<byte[]> Decode(ReadOnlySpan<byte> input, DateTimeOffset receivedAt)
    {
        if (input.IsEmpty || input.Length > MaximumEnvelope) throw new ActionEnvelopeException("Envelope size is invalid.");
        var decoder = new Decoder(input);
        uint major = decoder.UInt32(1);
        uint minor = decoder.UInt32(2);
        string sessionId = decoder.String(3, 128);
        ulong sequence = decoder.UInt64(4);
        var actionId = new Guid(decoder.Span(5, 16, exact: true), bigEndian: true);
        string actionType = decoder.String(6, 128);
        string schema = decoder.String(7, 128);
        uint schemaVersion = decoder.UInt32(8);
        byte[] bindingDigest = decoder.Span(9, 32, exact: true).ToArray();
        ulong monotonic = decoder.UInt64(10);
        if (monotonic > long.MaxValue) throw new ActionEnvelopeException("Monotonic value is invalid.");
        byte[] payload = decoder.Span(11, MaximumPayload).ToArray();
        byte[] previous = decoder.Span(12, 32, exact: true).ToArray();
        byte[] proof = decoder.Span(13, ProofLength, exact: true).ToArray();
        decoder.RequireEnd();

        var action = new AuthorizedAction<byte[]>(sessionId, sequence,
            actionId, actionType, schemaVersion, receivedAt,
            (long)monotonic, payload, payload, previous, proof, major, minor, schema, bindingDigest);
        // The decoder already enforces field order, minimal varints, and exact
        // lengths. Re-encoding is kept as an independent check on canonical form.
        byte[] canonical = Encode(action);
        if (!CryptographicOperations.FixedTimeEquals(canonical, input))
            throw new ActionEnvelopeException("Envelope is not canonical.");
        return action;
    }

    private static int SignedSize<T>(AuthorizedAction<T> action) =>
        VarintFieldSize(action.ProtocolMajor) + VarintFieldSize(action.ProtocolMinor)
        + BytesFieldSize(action.SessionId.Length) + VarintFieldSize(action.Sequence)
        + BytesFieldSize(16) + BytesFieldSize(action.ActionType.Length)
        + BytesFieldSize(action.RequestSchema.Length) + VarintFieldSize(action.SchemaVersion)
        + BytesFieldSize(32) + VarintFieldSize((ulong)action.ClientMonotonicMicros)
        + BytesFieldSize(action.RawPayload.Length) + BytesFieldSize(32);

    /// <summary>Writes fields 1 to 12. The caller must have validated the action.</summary>
    private static int WriteSigned<T>(Span<byte> output, int offset, AuthorizedAction<T> action)
    {
        offset = WriteVarintField(output, offset, 1, action.ProtocolMajor);
        offset = WriteVarintField(output, offset, 2, action.ProtocolMinor);
        offset = WriteIdentifier(output, offset, 3, action.SessionId);
        offset = WriteVarintField(output, offset, 4, action.Sequence);
        Span<byte> id = stackalloc byte[16];
        action.ActionId.TryWriteBytes(id, bigEndian: true, out _);
        offset = WriteBytes(output, offset, 5, id);
        offset = WriteIdentifier(output, offset, 6, action.ActionType);
        offset = WriteIdentifier(output, offset, 7, action.RequestSchema);
        offset = WriteVarintField(output, offset, 8, action.SchemaVersion);
        offset = WriteBytes(output, offset, 9, action.SessionBindingDigest.Span);
        offset = WriteVarintField(output, offset, 10, checked((ulong)action.ClientMonotonicMicros));
        offset = WriteBytes(output, offset, 11, action.RawPayload.Span);
        return WriteBytes(output, offset, 12, action.PreviousDigest.Span);
    }

    private static void Validate<T>(AuthorizedAction<T> action)
    {
        if (action.ProtocolMajor != ProtocolMajor || action.ProtocolMinor > ProtocolMinor
            || !Identifier(action.SessionId) || !Identifier(action.ActionType)
            || !Identifier(action.RequestSchema) || action.SchemaVersion == 0
            || action.ActionId == Guid.Empty || action.ClientMonotonicMicros < 0
            || action.RawPayload.Length > MaximumPayload || action.PreviousDigest.Length != 32
            || action.SessionBindingDigest.Length != 32)
            throw new ActionEnvelopeException("Envelope field is invalid.");
    }

    private static bool Identifier(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 128) return false;
        foreach (char character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('.' or '_' or '-')) return false;
        }
        return true;
    }

    // Field numbers are at most 13, so every key fits in one byte.
    private static int VarintFieldSize(ulong value) => 1 + VarintSize(value);

    private static int BytesFieldSize(int length) => 1 + VarintSize((ulong)length) + length;

    private static int VarintSize(ulong value) => (BitOperations.Log2(value | 1) + 7) / 7;

    private static int WriteVarintField(Span<byte> output, int offset, uint field, ulong value)
    {
        output[offset++] = (byte)(field << 3);
        return WriteVarint(output, offset, value);
    }

    private static int WriteBytes(Span<byte> output, int offset, uint field, ReadOnlySpan<byte> value)
    {
        output[offset++] = (byte)((field << 3) | 2);
        offset = WriteVarint(output, offset, (ulong)value.Length);
        value.CopyTo(output[offset..]);
        return offset + value.Length;
    }

    /// <summary>Writes a validated identifier. Identifiers are ASCII, so one char is one byte.</summary>
    private static int WriteIdentifier(Span<byte> output, int offset, uint field, string value)
    {
        output[offset++] = (byte)((field << 3) | 2);
        offset = WriteVarint(output, offset, (ulong)value.Length);
        return offset + Encoding.ASCII.GetBytes(value, output[offset..]);
    }

    private static int WriteVarint(Span<byte> output, int offset, ulong value)
    {
        while (value >= 0x80) { output[offset++] = (byte)(value | 0x80); value >>= 7; }
        output[offset++] = (byte)value;
        return offset;
    }

    private ref struct Decoder(ReadOnlySpan<byte> input)
    {
        private readonly ReadOnlySpan<byte> _input = input;
        private int _offset;
        private uint _lastField;

        public uint UInt32(uint field)
        { ulong value = UInt64(field); return value <= uint.MaxValue ? (uint)value : throw new ActionEnvelopeException("Integer overflow."); }

        public ulong UInt64(uint field) { Key(field, 0); return Varint(); }

        public string String(uint field, int maximum)
        {
            ReadOnlySpan<byte> bytes = Span(field, maximum);
            try { return StrictUtf8.GetString(bytes); }
            catch (DecoderFallbackException) { throw new ActionEnvelopeException("String is not valid UTF-8."); }
        }

        public ReadOnlySpan<byte> Span(uint field, int maximum, bool exact = false)
        {
            Key(field, 2);
            ulong rawLength = Varint();
            if (rawLength > int.MaxValue) throw new ActionEnvelopeException("Length is invalid.");
            int length = (int)rawLength;
            if (length > maximum || (exact && length != maximum) || _offset > _input.Length - length)
                throw new ActionEnvelopeException("Field length is invalid.");
            ReadOnlySpan<byte> result = _input.Slice(_offset, length); _offset += length; return result;
        }

        public readonly void RequireEnd()
        { if (_offset != _input.Length) throw new ActionEnvelopeException("Unknown or trailing fields are prohibited."); }

        private void Key(uint expected, ulong wire)
        {
            ulong key = Varint();
            ulong fieldNumber = key >> 3;
            if (fieldNumber > uint.MaxValue)
                throw new ActionEnvelopeException("Field number overflows.");
            uint field = (uint)fieldNumber;
            if (field != expected || field <= _lastField || (key & 7) != wire)
                throw new ActionEnvelopeException("Fields must be unique and canonically ordered.");
            _lastField = field;
        }

        private ulong Varint()
        {
            int start = _offset; ulong value = 0;
            for (int shift = 0; shift <= 63; shift += 7)
            {
                if (_offset >= _input.Length) throw new ActionEnvelopeException("Truncated varint.");
                byte current = _input[_offset++];
                if (shift == 63 && current > 1) throw new ActionEnvelopeException("Varint overflow.");
                value |= (ulong)(current & 0x7f) << shift;
                if ((current & 0x80) == 0)
                {
                    // A varint is minimal unless it ends in a zero group after the first byte.
                    if (current == 0 && _offset - start > 1)
                        throw new ActionEnvelopeException("Non-minimal varint.");
                    return value;
                }
            }
            throw new ActionEnvelopeException("Varint overflow.");
        }
    }
}

public sealed class ActionEnvelopeException(string message) : Exception(message);
