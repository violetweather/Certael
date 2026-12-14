#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace Certael.Unity
{
/// <summary>
/// Certael client for Unity WebGL builds. Uses the browser's WebCrypto through
/// certael-web.jspre; the private key is a non-extractable CryptoKey. Calls are
/// asynchronous because WebCrypto is. On other platforms use <see cref="CertaelClient"/>.
/// </summary>
public sealed class CertaelWebClient : MonoBehaviour
{
#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")] private static extern void CertaelWeb_Create(string objectName, int requestId);
    [DllImport("__Internal")] private static extern void CertaelWeb_SignRedemption(string objectName, int requestId,
        string ticketIdBase64, string challengeBase64);
    [DllImport("__Internal")] private static extern int CertaelWeb_ActivateSession(string bindingJson);
    [DllImport("__Internal")] private static extern void CertaelWeb_AuthorizeAction(string objectName, int requestId,
        string actionType, string requestSchema, int schemaVersion, string payloadBase64);
#endif

    [Serializable]
    private sealed class WebResult { public int id; public bool ok; public string value = ""; public string error = ""; }

    [Serializable]
    private sealed class WebBinding
    {
        public string sessionId = "", gameId = "", environmentId = "", matchId = "", buildId = "";
        public long expiresAtUnix; public string bindingDigest = ""; public long initialSequence;
    }

    private readonly Dictionary<int, TaskCompletionSource<byte[]>> _pending = new Dictionary<int, TaskCompletionSource<byte[]>>();
    private int _nextRequestId = 1;

    public static bool IsSupported =>
#if UNITY_WEBGL && !UNITY_EDITOR
        true;
#else
        false;
#endif

    /// <summary>Creates the session key and returns its 32-byte public key.</summary>
    public Task<byte[]> CreateSessionPublicKeyAsync()
    {
        int id = Begin(out Task<byte[]> task);
#if UNITY_WEBGL && !UNITY_EDITOR
        CertaelWeb_Create(gameObject.name, id);
#else
        Fail(id);
#endif
        return task;
    }

    public Task<byte[]> SignRedemptionAsync(Guid ticketId, byte[] challenge)
    {
        if (challenge is null || challenge.Length < 16 || challenge.Length > 256)
            throw new ArgumentException("Redemption challenge must be between 16 and 256 bytes.", nameof(challenge));
        int id = Begin(out Task<byte[]> task);
#if UNITY_WEBGL && !UNITY_EDITOR
        CertaelWeb_SignRedemption(gameObject.name, id, Convert.ToBase64String(UuidNetworkBytes(ticketId)),
            Convert.ToBase64String(challenge));
#else
        Fail(id);
#endif
        return task;
    }

    public bool ActivateSession(CertaelSessionBinding binding)
    {
        if (binding is null) throw new ArgumentNullException(nameof(binding));
        var web = new WebBinding
        {
            sessionId = binding.SessionId, gameId = binding.GameId, environmentId = binding.EnvironmentId,
            matchId = binding.MatchId, buildId = binding.BuildId, expiresAtUnix = binding.ExpiresAtUnix,
            bindingDigest = Convert.ToBase64String(binding.BindingDigest),
            initialSequence = checked((long)binding.InitialSequence)
        };
#if UNITY_WEBGL && !UNITY_EDITOR
        return CertaelWeb_ActivateSession(JsonUtility.ToJson(web)) == 1;
#else
        _ = web;
        return false;
#endif
    }

    /// <summary>Wraps untrusted intent in a signed envelope. The server decides the outcome.</summary>
    public Task<byte[]> AuthorizeActionAsync(string actionType, string requestSchema, uint schemaVersion, byte[] payload)
    {
        if (payload is null) throw new ArgumentNullException(nameof(payload));
        if (payload.Length > 64 * 1024) throw new ArgumentException("Action payload cannot exceed 64 KiB.", nameof(payload));
        int id = Begin(out Task<byte[]> task);
#if UNITY_WEBGL && !UNITY_EDITOR
        CertaelWeb_AuthorizeAction(gameObject.name, id, actionType, requestSchema, checked((int)schemaVersion),
            Convert.ToBase64String(payload));
#else
        Fail(id);
#endif
        return task;
    }

    /// <summary>Called by Certael.jslib through SendMessage.</summary>
    public void OnCertaelWebResult(string json)
    {
        WebResult result = JsonUtility.FromJson<WebResult>(json);
        if (!_pending.TryGetValue(result.id, out TaskCompletionSource<byte[]>? source) || source is null) return;
        _pending.Remove(result.id);
        if (result.ok) source.TrySetResult(Convert.FromBase64String(result.value));
        else source.TrySetException(new InvalidOperationException($"Certael web operation failed: {result.error}"));
    }

    private int Begin(out Task<byte[]> task)
    {
        int id = _nextRequestId++;
        var source = new TaskCompletionSource<byte[]>();
        _pending[id] = source;
        task = source.Task;
        return id;
    }

    private void Fail(int id)
    {
        if (_pending.TryGetValue(id, out TaskCompletionSource<byte[]>? source) && source is not null)
        {
            _pending.Remove(id);
            source.TrySetException(new PlatformNotSupportedException("CertaelWebClient runs only in WebGL builds."));
        }
    }

    private static byte[] UuidNetworkBytes(Guid value)
    {
        string text = value.ToString("N");
        var bytes = new byte[16];
        for (int index = 0; index < bytes.Length; index++) bytes[index] = Convert.ToByte(text.Substring(index * 2, 2), 16);
        return bytes;
    }

    private void OnDestroy()
    {
        foreach (TaskCompletionSource<byte[]> source in _pending.Values)
            source.TrySetCanceled();
        _pending.Clear();
    }
}
}
