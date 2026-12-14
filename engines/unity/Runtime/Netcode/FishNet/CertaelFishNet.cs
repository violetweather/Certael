#nullable enable
using System;
using FishNet;
using FishNet.Broadcast;
using FishNet.Connection;
using FishNet.Transporting;

namespace Certael.Unity.Netcode
{
/// <summary>Client → server: one Certael envelope plus a request ID for correlation.</summary>
public struct CertaelActionRequestBroadcast : IBroadcast
{
    public ulong RequestId;
    public byte[] Envelope;
}

/// <summary>Server → client: the authoritative outcome for one request.</summary>
public struct CertaelActionResultBroadcast : IBroadcast
{
    public ulong RequestId;
    public bool Accepted;
    public string PublicReason;
    public byte[] Payload;
}

/// <summary>
/// Wires Certael into Fish-Net with broadcasts. Requests require an authenticated
/// connection and use the reliable channel.
/// </summary>
public static class CertaelFishNet
{
    private static CertaelServerRouter? _router;
    private static CertaelNetcodeClient? _client;

    public static void RegisterServer(CertaelServerRouter router)
    {
        _router = router ?? throw new ArgumentNullException(nameof(router));
        InstanceFinder.ServerManager.RegisterBroadcast<CertaelActionRequestBroadcast>(OnRequest, true);
    }

    public static void UnregisterServer()
    {
        InstanceFinder.ServerManager.UnregisterBroadcast<CertaelActionRequestBroadcast>(OnRequest);
        _router = null;
    }

    public static void RegisterClient(CertaelNetcodeClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        InstanceFinder.ClientManager.RegisterBroadcast<CertaelActionResultBroadcast>(OnResult);
    }

    public static void UnregisterClient()
    {
        InstanceFinder.ClientManager.UnregisterBroadcast<CertaelActionResultBroadcast>(OnResult);
        _client = null;
    }

    /// <summary>Creates the envelope and sends it to the server. Returns the request ID.</summary>
    public static ulong Send(CertaelNetcodeClient client, string actionType, string requestSchema,
        uint schemaVersion, byte[] payload)
    {
        ulong requestId = client.Prepare(actionType, requestSchema, schemaVersion, payload, out byte[] envelope);
        InstanceFinder.ClientManager.Broadcast(new CertaelActionRequestBroadcast
            { RequestId = requestId, Envelope = envelope }, Channel.Reliable);
        return requestId;
    }

    private static void OnRequest(NetworkConnection connection, CertaelActionRequestBroadcast message, Channel channel)
    {
        CertaelServerRouter? router = _router;
        CertaelActionResponse response = router is null || message.Envelope is null
            || message.Envelope.Length > CertaelServerVerifier.MaximumPayloadBytes + 2048
            ? CertaelActionResponse.Reject("INVALID_ACTION_PROOF")
            : router.Process(unchecked((ulong)(uint)connection.ClientId), message.Envelope);
        connection.Broadcast(new CertaelActionResultBroadcast
        {
            RequestId = message.RequestId,
            Accepted = response.Accepted,
            PublicReason = response.PublicReason ?? "",
            Payload = response.Payload ?? Array.Empty<byte>()
        }, true, Channel.Reliable);
    }

    private static void OnResult(CertaelActionResultBroadcast message, Channel channel) =>
        _client?.Complete(message.RequestId, new CertaelActionResponse
        {
            Accepted = message.Accepted,
            PublicReason = message.PublicReason ?? "",
            Payload = message.Payload ?? Array.Empty<byte>()
        });
}
}
