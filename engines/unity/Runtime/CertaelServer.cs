#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace Certael.Unity
{
/// <summary>
/// Server-owned binding for one player connection, saved when your authoritative server
/// redeemed the player's ticket. Never fill it from client-supplied data.
/// </summary>
public sealed class CertaelServerSession
{
    public string SessionId = "";
    public byte[] BindingDigest = Array.Empty<byte>();
    public byte[] EphemeralPublicKey = Array.Empty<byte>();
    public uint ProtocolMinimum = 1, ProtocolMaximum = 1;
    public ulong MinimumSequence = 1, MaximumSequence = ulong.MaxValue;
    public long ExpiresAtUnix;
}

/// <summary>A verified, still untrusted request. Validate the payload against server state.</summary>
public sealed class CertaelVerifiedAction
{
    public Guid ActionId;
    public ulong Sequence;
    public string ActionType = "", RequestSchema = "";
    public uint SchemaVersion;
    public long ClientMonotonicMicros;
    public byte[] Payload = Array.Empty<byte>();
    public byte[] SignedDigest = Array.Empty<byte>();
    public byte[] PreviousActionDigest = Array.Empty<byte>();
}

/// <summary>What your server tells the client about one action.</summary>
public struct CertaelActionResponse
{
    public bool Accepted;
    public string PublicReason;
    public byte[] Payload;

    public static CertaelActionResponse Accept(byte[]? payload = null) =>
        new CertaelActionResponse { Accepted = true, PublicReason = "ACCEPTED", Payload = payload ?? Array.Empty<byte>() };

    public static CertaelActionResponse Reject(string publicReason) =>
        new CertaelActionResponse { Accepted = false, PublicReason = publicReason, Payload = Array.Empty<byte>() };
}

/// <summary>Maps a netcode connection to the session your server redeemed for it.</summary>
public interface ICertaelSessionResolver
{
    bool TryGetSession(ulong connectionId, out CertaelServerSession session);
}

/// <summary>
/// Runs after verification and admission. Validate the request against trusted server
/// state, commit the change, and return the response. This is your game logic.
/// </summary>
public interface ICertaelServerActionHandler
{
    CertaelActionResponse Handle(ulong connectionId, CertaelVerifiedAction action);
}

/// <summary>Verifies envelopes with the native runtime (the same code as every server SDK).</summary>
public static class CertaelServerVerifier
{
    public const int MaximumPayloadBytes = 64 * 1024;

    public static bool TryVerify(CertaelServerSession session, byte[] envelope,
        out CertaelVerifiedAction action, out string publicReason)
    {
        action = new CertaelVerifiedAction();
        if (session is null || envelope is null || session.BindingDigest.Length != 32
            || session.EphemeralPublicKey.Length != 32 || string.IsNullOrEmpty(session.SessionId))
        { publicReason = "INVALID_SESSION_BINDING"; return false; }
        if (envelope.Length == 0 || envelope.Length > MaximumPayloadBytes + 2048)
        { publicReason = "INVALID_ACTION_PROOF"; return false; }
        if (session.ExpiresAtUnix <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
        { publicReason = "SESSION_EXPIRED"; return false; }

        byte[] sessionId = Encoding.UTF8.GetBytes(session.SessionId);
        GCHandle sessionHandle = GCHandle.Alloc(sessionId, GCHandleType.Pinned);
        GCHandle digestHandle = GCHandle.Alloc(session.BindingDigest, GCHandleType.Pinned);
        GCHandle keyHandle = GCHandle.Alloc(session.EphemeralPublicKey, GCHandleType.Pinned);
        try
        {
            var native = new CertaelNative.VerifiedSession
            {
                StructSize = (nuint)Marshal.SizeOf<CertaelNative.VerifiedSession>(),
                AbiVersion = CertaelNative.AbiVersion,
                ExpectedSessionId = new CertaelNative.StringView
                    { Data = sessionHandle.AddrOfPinnedObject(), Length = (nuint)sessionId.Length },
                ExpectedBindingDigest = new CertaelNative.BytesView
                    { Data = digestHandle.AddrOfPinnedObject(), Length = 32 },
                EphemeralPublicKey = new CertaelNative.BytesView
                    { Data = keyHandle.AddrOfPinnedObject(), Length = 32 },
                ProtocolMinimum = session.ProtocolMinimum, ProtocolMaximum = session.ProtocolMaximum
            };
            byte[] payload = new byte[MaximumPayloadBytes];
            CertaelNative.VerifiedAction result = CertaelNative.VerifiedAction.Create();
            CertaelNative.Result status = CertaelNative.certael_server_verify_action_v1(ref native, envelope,
                (nuint)envelope.Length, payload, (nuint)payload.Length, ref result);
            if (status != CertaelNative.Result.Ok)
            { publicReason = "INVALID_ACTION_PROOF"; return false; }
            int payloadLength = checked((int)result.PayloadLength);
            Array.Resize(ref payload, payloadLength);
            action = new CertaelVerifiedAction
            {
                ActionId = FromNetworkBytes(result.ActionId),
                Sequence = result.Sequence,
                ActionType = Encoding.ASCII.GetString(result.ActionType, 0, checked((int)result.ActionTypeLength)),
                RequestSchema = Encoding.ASCII.GetString(result.RequestSchema, 0, checked((int)result.RequestSchemaLength)),
                SchemaVersion = result.SchemaVersion,
                ClientMonotonicMicros = result.ClientMonotonicMicros,
                Payload = payload,
                SignedDigest = (byte[])result.ActionDigest.Clone(),
                PreviousActionDigest = (byte[])result.PreviousActionDigest.Clone()
            };
            if (action.Sequence < session.MinimumSequence || action.Sequence > session.MaximumSequence)
            { publicReason = "SEQUENCE_OUT_OF_RANGE"; return false; }
            publicReason = "VERIFIED";
            return true;
        }
        finally
        {
            sessionHandle.Free(); digestHandle.Free(); keyHandle.Free();
        }
    }

    private static Guid FromNetworkBytes(byte[] value)
    {
        var builder = new StringBuilder(32);
        foreach (byte item in value) builder.Append(item.ToString("x2"));
        return Guid.ParseExact(builder.ToString(), "N");
    }
}

/// <summary>
/// In-process admission for a dedicated server that owns a session for its whole life:
/// rejects duplicate action IDs and enforces strictly increasing sequence numbers.
/// Servers that share sessions across processes must use a durable admission store
/// (see the server SDKs) instead.
/// </summary>
public sealed class CertaelActionGuard
{
    private readonly object _gate = new object();
    private readonly Dictionary<string, ulong> _lastSequence = new Dictionary<string, ulong>(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<Guid>> _recent = new Dictionary<string, HashSet<Guid>>(StringComparer.Ordinal);

    public bool TryAdmit(string sessionId, CertaelVerifiedAction action, out string publicReason)
    {
        lock (_gate)
        {
            if (!_recent.TryGetValue(sessionId, out HashSet<Guid>? seen) || seen is null)
            {
                seen = new HashSet<Guid>();
                _recent[sessionId] = seen;
            }
            if (seen.Contains(action.ActionId)) { publicReason = "DUPLICATE_ACTION"; return false; }
            if (_lastSequence.TryGetValue(sessionId, out ulong last) && action.Sequence <= last)
            { publicReason = "REPLAY"; return false; }
            _lastSequence[sessionId] = action.Sequence;
            seen.Add(action.ActionId);
            if (seen.Count > 4096) seen.Clear();
            publicReason = "ADMITTED";
            return true;
        }
    }

    public void Forget(string sessionId)
    {
        lock (_gate) { _lastSequence.Remove(sessionId); _recent.Remove(sessionId); }
    }
}

/// <summary>
/// Transport-neutral server pipeline used by the Mirror, Fish-Net, and Netcode for
/// GameObjects adapters: resolve session → verify → admit once → your handler.
/// </summary>
public sealed class CertaelServerRouter
{
    private readonly ICertaelSessionResolver _sessions;
    private readonly ICertaelServerActionHandler _handler;
    private readonly CertaelActionGuard _guard;

    public CertaelServerRouter(ICertaelSessionResolver sessions, ICertaelServerActionHandler handler,
        CertaelActionGuard? guard = null)
    {
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
        _guard = guard ?? new CertaelActionGuard();
    }

    public CertaelActionGuard Guard => _guard;

    public CertaelActionResponse Process(ulong connectionId, byte[] envelope)
    {
        if (!_sessions.TryGetSession(connectionId, out CertaelServerSession session))
            return CertaelActionResponse.Reject("SESSION_NOT_FOUND");
        if (!CertaelServerVerifier.TryVerify(session, envelope, out CertaelVerifiedAction action, out string reason))
            return CertaelActionResponse.Reject(reason);
        if (!_guard.TryAdmit(session.SessionId, action, out reason))
            return CertaelActionResponse.Reject(reason);
        try
        {
            return _handler.Handle(connectionId, action);
        }
        catch (Exception)
        {
            return CertaelActionResponse.Reject("INDETERMINATE");
        }
    }
}

/// <summary>
/// Client helper: wraps intent into a Certael envelope and tracks request IDs so results
/// from the server can be matched to the request that caused them.
/// </summary>
public sealed class CertaelNetcodeClient
{
    private readonly CertaelClient _client;
    private ulong _nextRequestId = 1;

    public CertaelNetcodeClient(CertaelClient client) =>
        _client = client ?? throw new ArgumentNullException(nameof(client));

    public event Action<ulong, CertaelActionResponse>? ResultReceived;

    /// <summary>Creates the envelope and returns the request ID to send with it.</summary>
    public ulong Prepare(string actionType, string requestSchema, uint schemaVersion, byte[] payload,
        out byte[] envelope)
    {
        envelope = _client.AuthorizeAction(actionType, requestSchema, schemaVersion, payload);
        return _nextRequestId++;
    }

    public void Complete(ulong requestId, CertaelActionResponse response) => ResultReceived?.Invoke(requestId, response);
}
}
