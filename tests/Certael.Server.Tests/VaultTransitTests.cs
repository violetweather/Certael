using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Certael.Server.Sessions;

namespace Certael.Server.Tests;

public class VaultTransitTests
{
    private sealed class Transit(ECDsa key) : HttpMessageHandler
    {
        public int Version = 2;
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            Assert.Equal("https://vault.invalid/v1/transit/sign/demo", request.RequestUri!.AbsoluteUri);
            Assert.Equal("fixture", request.Headers.GetValues("X-Vault-Token").Single());
            using var data = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Assert.Equal(2, data.RootElement.GetProperty("key_version").GetInt32());
            var signature = key.SignData(data.RootElement.GetProperty("input").GetBytesFromBase64(), HashAlgorithmName.SHA256);
            var value = $"vault:v{Version}:" + System.Buffers.Text.Base64Url.EncodeToString(signature);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { data = new { signature = value } }))
            };
        }
    }

    [Fact]
    public async Task ValidatesScopeVersionAndPublicPin()
    {
        var token = TestContext.Current.CancellationToken;
        using var privateKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var now = DateTimeOffset.UtcNow;
        using var ring = new BootstrapSigningKeyRing([new("a", ECDsa.Create(privateKey.ExportParameters(false)),
            now.AddMinutes(-1), now.AddMinutes(1), TenantId: "t")], "a");
        string path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, "fixture", token);
            using var handler = new Transit(privateKey);
            using var signer = new VaultTransitSigner(ring, new("https://vault.invalid"), "demo", 2, path, handler);
            byte[] msg = [1, 2, 3];
            await Assert.ThrowsAsync<CryptographicException>(() => signer.SignAsync(msg, "other", "e", now, token).AsTask());
            Assert.Equal(0, handler.Calls);
            var sig = await signer.SignAsync(msg, "t", "e", now, token);
            Assert.True(privateKey.VerifyData(msg, sig.Signature, HashAlgorithmName.SHA256));
            handler.Version = 1;
            await Assert.ThrowsAsync<CryptographicException>(() => signer.SignAsync(msg, "t", "e", now, token).AsTask());
            handler.Version = 2;
            privateKey.GenerateKey(ECCurve.NamedCurves.nistP256);
            await Assert.ThrowsAsync<CryptographicException>(() => signer.SignAsync(msg, "t", "e", now, token).AsTask());
            Assert.Throws<ArgumentException>(() => new VaultTransitSigner(ring, new("http://vault.invalid"), "demo", 2, path, handler));
        }
        finally { File.Delete(path); }
    }
}
