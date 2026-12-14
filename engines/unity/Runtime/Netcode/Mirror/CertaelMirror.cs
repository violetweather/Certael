using System;
using Mirror;

namespace Certael.Unity.Netcode
{
/// <summary>Client → server: one Certael envelope plus a request ID for correlation.</summary>
public struct CertaelActionRequestMessage : NetworkMessage
{
    public ulong RequestId;
    public byte[] Envelope;
}

/// <summary>Server → client: the authoritative outcome for one request.</summary>
public struct CertaelActionResultMessage : NetworkMessage
{
    public ulong RequestId;
    public bool Accepted;
    public string PublicReason;
    public byte[] Payload;
}

/// <summary>
/// Wires Certael into Mirror. Call <see cref="RegisterServer"/> when the server starts and
/// <see cref="RegisterClient"/> when the client connects. Messages require an
/// authenticated Mirror connection, and the envelope travels on the reliable channel.
/// </summary>
public static class CertaelMirror
{
    public static void RegisterServer(CertaelServerRouter router)
    {
        if (router is null) throw new ArgumentNullException(nameof(router));
        NetworkServer.RegisterHandler<CertaelActionRequestMessage>((connection, message) =>
        {
            CertaelActionResponse response = message.Envelope is null
                || message.Envelope.Length > CertaelServerVerifier.MaximumPayloadBytes + 2048
                ? CertaelActionResponse.Reject("INVALID_ACTION_PROOF")
                : router.Process(unchecked((ulong)(uint)connection.connectionId), message.Envelope);
            connection.Send(new CertaelActionResultMessage
            {
                RequestId = message.RequestId,
                Accepted = response.Accepted,
                PublicReason = response.PublicReason ?? "",
                Payload = response.Payload ?? Array.Empty<byte>()
            });
        }, requireAuthentication: true);
    }

    public static void UnregisterServer() => NetworkServer.UnregisterHandler<CertaelActionRequestMessage>();

    public static void RegisterClient(CertaelNetcodeClient client)
    {
        if (client is null) throw new ArgumentNullException(nameof(client));
        NetworkClient.RegisterHandler<CertaelActionResultMessage>(message => client.Complete(message.RequestId,
            new CertaelActionResponse
            {
                Accepted = message.Accepted,
                PublicReason = message.PublicReason ?? "",
                Payload = message.Payload ?? Array.Empty<byte>()
            }), requireAuthentication: true);
    }

    /// <summary>Creates the envelope and sends it to the server. Returns the request ID.</summary>
    public static ulong Send(CertaelNetcodeClient client, string actionType, string requestSchema,
        uint schemaVersion, byte[] payload)
    {
        ulong requestId = client.Prepare(actionType, requestSchema, schemaVersion, payload, out byte[] envelope);
        NetworkClient.Send(new CertaelActionRequestMessage { RequestId = requestId, Envelope = envelope },
            Channels.Reliable);
        return requestId;
    }
}
}
