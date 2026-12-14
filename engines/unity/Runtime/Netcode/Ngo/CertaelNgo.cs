using System;
using Unity.Collections;
using Unity.Netcode;

namespace Certael.Unity.Netcode
{
/// <summary>
/// Wires Certael into Netcode for GameObjects (2.x) with named messages. Envelopes use
/// reliable, fragmented, sequenced delivery so large payloads arrive intact and in order.
/// </summary>
public static class CertaelNgo
{
    public const string RequestMessage = "certael.action.request";
    public const string ResultMessage = "certael.action.result";
    private const int MaximumMessageBytes = CertaelServerVerifier.MaximumPayloadBytes + 4096;

    public static void RegisterServer(NetworkManager manager, CertaelServerRouter router)
    {
        if (manager is null) throw new ArgumentNullException(nameof(manager));
        if (router is null) throw new ArgumentNullException(nameof(router));
        manager.CustomMessagingManager.RegisterNamedMessageHandler(RequestMessage, (sender, reader) =>
        {
            ulong requestId = 0;
            CertaelActionResponse response;
            try
            {
                reader.ReadValueSafe(out requestId);
                reader.ReadValueSafe(out byte[] envelope);
                response = envelope.Length > CertaelServerVerifier.MaximumPayloadBytes + 2048
                    ? CertaelActionResponse.Reject("INVALID_ACTION_PROOF")
                    : router.Process(sender, envelope);
            }
            catch (Exception)
            {
                response = CertaelActionResponse.Reject("INVALID_ACTION_PROOF");
            }
            using var writer = new FastBufferWriter(256, Allocator.Temp, MaximumMessageBytes);
            writer.WriteValueSafe(requestId);
            writer.WriteValueSafe(response.Accepted);
            writer.WriteValueSafe(response.PublicReason ?? "");
            writer.WriteValueSafe(response.Payload ?? Array.Empty<byte>());
            manager.CustomMessagingManager.SendNamedMessage(ResultMessage, sender, writer,
                NetworkDelivery.ReliableFragmentedSequenced);
        });
    }

    public static void UnregisterServer(NetworkManager manager) =>
        manager.CustomMessagingManager.UnregisterNamedMessageHandler(RequestMessage);

    public static void RegisterClient(NetworkManager manager, CertaelNetcodeClient client)
    {
        if (manager is null) throw new ArgumentNullException(nameof(manager));
        if (client is null) throw new ArgumentNullException(nameof(client));
        manager.CustomMessagingManager.RegisterNamedMessageHandler(ResultMessage, (sender, reader) =>
        {
            if (sender != NetworkManager.ServerClientId) return;
            reader.ReadValueSafe(out ulong requestId);
            reader.ReadValueSafe(out bool accepted);
            reader.ReadValueSafe(out string reason);
            reader.ReadValueSafe(out byte[] payload);
            client.Complete(requestId, new CertaelActionResponse
                { Accepted = accepted, PublicReason = reason, Payload = payload });
        });
    }

    /// <summary>Creates the envelope and sends it to the server. Returns the request ID.</summary>
    public static ulong Send(NetworkManager manager, CertaelNetcodeClient client, string actionType,
        string requestSchema, uint schemaVersion, byte[] payload)
    {
        ulong requestId = client.Prepare(actionType, requestSchema, schemaVersion, payload, out byte[] envelope);
        using var writer = new FastBufferWriter(256, Allocator.Temp, MaximumMessageBytes);
        writer.WriteValueSafe(requestId);
        writer.WriteValueSafe(envelope);
        manager.CustomMessagingManager.SendNamedMessage(RequestMessage, NetworkManager.ServerClientId, writer,
            NetworkDelivery.ReliableFragmentedSequenced);
        return requestId;
    }
}
}
