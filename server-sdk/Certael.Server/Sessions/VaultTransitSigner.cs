using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Certael.Server.Cryptography;

namespace Certael.Server.Sessions;

/// <summary>Version-pinned Vault Transit ECDSA P-256 signing with local verification.</summary>
public sealed class VaultTransitSigner : IBootstrapSigningProvider, IDisposable
{
    private readonly BootstrapSigningKeyRing _keys;
    private readonly HttpClient _client;
    private readonly string _tokenPath;
    private readonly int _version;
    private readonly Uri _endpoint;

    public VaultTransitSigner(BootstrapSigningKeyRing keys, Uri address, string name,
        int version, string tokenPath)
        : this(keys, address, name, version, tokenPath, new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseCookies = false, UseProxy = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(3)
        }) { }

    internal VaultTransitSigner(BootstrapSigningKeyRing keys, Uri address, string name,
        int version, string tokenPath, HttpMessageHandler handler)
    {
        if (!address.IsAbsoluteUri || address.Scheme != Uri.UriSchemeHttps ||
            address.PathAndQuery != "/" || address.Fragment != "" || address.UserInfo != "" ||
            name.Length is < 1 or > 128 || name.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            || version < 1 || !Path.IsPathFullyQualified(tokenPath))
            throw new ArgumentException("Invalid Vault signing configuration.");
        _endpoint = new Uri(address, "v1/transit/sign/" + name);
        _version = version;
        _tokenPath = tokenPath;
        _keys = keys;
        _client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3), MaxResponseContentBufferSize = 8192 };
    }

    public BootstrapSignature Sign(ReadOnlyMemory<byte> message, string tenantId,
        string environmentId, DateTimeOffset now) =>
        throw new NotSupportedException("Vault requires IssueAsync.");

    public async ValueTask<BootstrapSignature> SignAsync(ReadOnlyMemory<byte> message, string tenantId,
        string environmentId, DateTimeOffset now, CancellationToken token)
    {
        var key = _keys.Active(now, tenantId, environmentId);
        if (key.Key.KeySize != 256) throw new CryptographicException("Expected a P-256 verification key.");
        byte[] input = key.PostQuantumKey == null ? message.ToArray() : HybridSignature.Bind(message.Span);
        try
        {
            string credential = (await File.ReadAllTextAsync(_tokenPath, token).ConfigureAwait(false)).Trim();
            if (credential.Length is < 1 or > 8192 || credential.Any(c => c < '!' || c > '~'))
                throw new CryptographicException("Invalid Vault credential.");
            using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint);
            request.Headers.Add("X-Vault-Token", credential);
            request.Content = JsonContent.Create(new { input, key_version = _version,
                hash_algorithm = "sha2-256", marshaling_algorithm = "jws" });
            using var response = await _client.SendAsync(request, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
            var signature = json.RootElement.GetProperty("data").GetProperty("signature").GetString();
            string prefix = FormattableString.Invariant($"vault:v{_version}:");
            if (signature == null || !signature.StartsWith(prefix, StringComparison.Ordinal))
                throw new CryptographicException("Unexpected Vault key version.");
            byte[] raw = System.Buffers.Text.Base64Url.DecodeFromChars(signature.AsSpan(prefix.Length));
            if (raw.Length != 64 || !key.Key.VerifyData(input, raw, HashAlgorithmName.SHA256))
                throw new CryptographicException("Vault signature did not match the active public key.");
            return new(key.KeyId, key.PostQuantumKey == null ? raw :
                HybridSignature.Combine(raw, key.PostQuantumKey, input));
        }
        catch (Exception e) when (!token.IsCancellationRequested &&
            e is IOException or UnauthorizedAccessException or HttpRequestException or JsonException or
            InvalidOperationException or KeyNotFoundException or FormatException or OperationCanceledException)
        {
            throw new CryptographicException("Vault Transit signing unavailable.");
        }
    }

    public void Dispose() => _client.Dispose();
}
