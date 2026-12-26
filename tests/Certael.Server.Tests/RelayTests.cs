extern alias relay;

using Certael.Unity;
using Microsoft.AspNetCore.TestHost;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Certael.Server.Tests;

public class RelayTests
{
    // Control only the local match cooldown. Client proofs and tickets keep their real clocks.
    private sealed class MatchClock : TimeProvider
    {
        private long ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref ticks);
        public void Advance() => Interlocked.Add(ref ticks, TimeSpan.FromMilliseconds(180).Ticks);
    }

    [Theory]
    [InlineData("/play", "{}")]
    [InlineData("/play", "{\"token\":null}")]
    [InlineData("/join", "{}")]
    [InlineData("/join", "{\"key\":null}")]
    public async Task MissingOrNullCredentialsAreRejectedAtBinding(string path, string json)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var app = relay::RelayHost.Create([], web => web.UseTestServer());
        await app.StartAsync(ct);
        using var http = app.GetTestClient();
        using var body = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        using var response = await http.PostAsync(path, body, ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task NativeUnityClientsUseRealServerAdmissionAndViewFiltering()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new MatchClock();
        await using var app = relay::RelayHost.Create([], web => web.UseTestServer(), clock);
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
        using var third = await http.PostAsJsonAsync("/join", new { key = new byte[32] }, ct);
        Assert.Equal(HttpStatusCode.Conflict, third.StatusCode);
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

        async Task<JsonElement> Move(bool first, byte command, string expected = "ACCEPTED", bool advance = true)
        {
            if (advance) clock.Advance();
            var player = first ? left : right;
            var next = await Post("/play", new
            {
                token = first ? token : other,
                envelope = player.AuthorizeAction("arena.turn", "arena.Move.v1", 1, [command])
            });
            Assert.Equal(expected, next.GetProperty("reason").GetString());
            return next;
        }

        await Move(true, 2, "COOLDOWN", advance: false);
        await Move(true, 4, "CANNOT_BUY");
        await Move(true, 2);
        await Move(true, 2);
        var crystal = await Move(true, 2);
        Assert.Equal(1, crystal.GetProperty("coins").GetInt32());
        Assert.Equal(1, crystal.GetProperty("score").GetInt32());
        var shield = await Move(true, 4);
        Assert.Equal(0, shield.GetProperty("coins").GetInt32());
        Assert.Equal(1, shield.GetProperty("shields").GetInt32());
        await Move(false, 1);
        await Move(false, 1);
        var adjacent = await Move(false, 1);
        Assert.Equal(4, adjacent.GetProperty("other").GetInt32());
        await Move(false, 1, "BLOCKED");
        var deflected = await Move(false, 3);
        Assert.Equal(adjacent.GetProperty("score").GetInt32(), deflected.GetProperty("score").GetInt32());
        Assert.Equal(0, (await Post("/play", new { token })).GetProperty("shields").GetInt32());

        // A crystal can respawn at any free cell. Finish via legal movement and adjacent strikes.
        var state = deflected;
        for (int i = 0; i < 50 && state.GetProperty("result").GetString() == ""; i++)
        {
            int target = (await Post("/play", new { token })).GetProperty("cell").GetInt32();
            int delta = target - state.GetProperty("cell").GetInt32();
            state = await Move(false, (byte)(Math.Abs(delta) == 1 ? 3 : delta < 0 ? 1 : 2));
        }
        Assert.Equal("WIN", state.GetProperty("result").GetString());
        Assert.Equal(5, state.GetProperty("score").GetInt32());
        var final = await Move(true, 2, "FINISHED");
        Assert.Equal("LOSS", final.GetProperty("result").GetString());
        Assert.Equal(state.GetProperty("turn").GetInt32(), final.GetProperty("turn").GetInt32());
    }
}
