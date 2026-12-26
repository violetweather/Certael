extern alias relay;

using Certael.Unity;
using Microsoft.AspNetCore.TestHost;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Certael.Server.Tests;

public class RelayTests
{
    [Fact]
    public async Task NativeUnityClientsUseRealServerAdmissionAndViewFiltering()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var app = relay::RelayHost.Create([], web => web.UseTestServer());
        await app.StartAsync(ct);
        using var http = app.GetTestClient();
        using var left = new CertaelClient();
        using var right = new CertaelClient();

        async Task<JsonElement> Post(string route, object body)
        {
            using var response = await http.PostAsJsonAsync(route, body, ct);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        }
        async Task<string> Join(CertaelClient player)
        {
            var offer = await Post("/join", new { key = player.CreateSessionPublicKey() });
            Guid ticket = offer.GetProperty("ticket").GetGuid();
            byte[] signature = player.SignRedemption(ticket, offer.GetProperty("challenge").GetBytesFromBase64());
            var proof = new { ticket, signature };
            var start = await Post("/start", proof);
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsJsonAsync("/start", proof, ct)).StatusCode);
            player.ActivateSession(new CertaelSessionBinding
            {
                SessionId = start.GetProperty("session").GetString()!, GameId = "arena", EnvironmentId = "dev",
                MatchId = "round", BuildId = "demo", BindingDigest = start.GetProperty("digest").GetBytesFromBase64(),
                InitialSequence = 1, ExpiresAtUnix = start.GetProperty("expires").GetInt64()
            });
            return start.GetProperty("token").GetString()!;
        }
        var token = await Join(left);
        var other = await Join(right);
        var view = await Post("/play", new { token });
        Assert.Equal(-1, view.GetProperty("other").GetInt32());
        byte[] envelope = left.AuthorizeAction("arena.turn", "arena.Move.v1", 1, [2]);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await http.PostAsJsonAsync("/play", new { token = other, envelope }, ct)).StatusCode);
        var play = new { token, envelope };
        var responses = await Task.WhenAll(http.PostAsJsonAsync("/play", play, ct), http.PostAsJsonAsync("/play", play, ct));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(1, (await Post("/play", new { token })).GetProperty("cell").GetInt32());
        Assert.Equal(8, (await Post("/play", new { token = other })).GetProperty("cell").GetInt32());
    }
}
