extern alias eventworker;

using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using eventworker::Certael.EventWorker.Notifications;

namespace Certael.Server.Tests;

public sealed class NotificationSenderTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("certael-notify-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void DeliveryRoutesAreScopedToTheOriginalTenant()
    {
        var first = new NotificationEndpointOptions { Name = "ops", TenantId = "a" };
        var second = first with { TenantId = "b" };
        var routes = new NotificationOptions { Endpoints = [first, second] }.DeliveryRoutes();
        Assert.Same(first, routes[("a", "ops")]);
        Assert.Same(second, routes[("b", "ops")]);
        Assert.False(new NotificationOptions { Endpoints = [second] }
            .DeliveryRoutes().ContainsKey(("a", "ops")));
    }

    [Fact]
    public async Task GenericWebhookIsSignedOverTimestampAndBody()
    {
        var handler = new RecordingHandler(HttpStatusCode.NoContent);
        byte[] secret = RandomNumberGenerator.GetBytes(32);
        string secretFile = Secret("secret", secret);
        NotificationSendResult result = await Senders(handler).SendAsync(new NotificationEndpointOptions
        {
            Name = "siem", Kind = NotificationEndpointKind.Generic, TenantId = "tenant-a",
            UrlFile = Secret("url", "https://hooks.example.com/certael"), SigningSecretFile = secretFile
        }, Payload(), TestContext.Current.CancellationToken);

        Assert.Equal(new NotificationSendResult(true, false, 204, null), result);
        HttpRequestMessage request = Assert.Single(handler.Requests);
        string timestamp = request.Headers.GetValues("X-Certael-Timestamp").Single();
        string expected = "v1=" + Convert.ToHexString(HMACSHA256.HashData(secret,
            Encoding.UTF8.GetBytes($"{timestamp}.{handler.Bodies[0]}"))).ToLowerInvariant();
        Assert.Equal(expected, request.Headers.GetValues("X-Certael-Signature").Single());
        Assert.Equal("CaseOpened", request.Headers.GetValues("X-Certael-Event").Single());
        using JsonDocument body = JsonDocument.Parse(handler.Bodies[0]);
        Assert.Equal("Wall hack <@here>", body.RootElement.GetProperty("caseTitle").GetString());
    }

    [Fact]
    public async Task DiscordPayloadNeverPingsAndOmitsPlayerUnlessIncluded()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK);
        await Senders(handler).SendAsync(Endpoint(NotificationEndpointKind.Discord), Payload(),
            TestContext.Current.CancellationToken);
        using JsonDocument body = JsonDocument.Parse(handler.Bodies[0]);
        Assert.Equal(0, body.RootElement.GetProperty("allowed_mentions").GetProperty("parse")
            .GetArrayLength());
        JsonElement embed = body.RootElement.GetProperty("embeds")[0];
        Assert.Equal("https://console.example.com/?case=x", embed.GetProperty("url").GetString());
        Assert.DoesNotContain(embed.GetProperty("fields").EnumerateArray(),
            field => field.GetProperty("name").GetString() == "Player");
        Assert.DoesNotContain("player-secret", handler.Bodies[0]);
    }

    [Fact]
    public async Task SlackPayloadEscapesControlSequences()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK);
        await Senders(handler).SendAsync(Endpoint(NotificationEndpointKind.Slack), Payload(),
            TestContext.Current.CancellationToken);
        using JsonDocument body = JsonDocument.Parse(handler.Bodies[0]);
        string text = body.RootElement.GetProperty("blocks")[0].GetProperty("text")
            .GetProperty("text").GetString()!;
        Assert.Contains("Wall hack &lt;@here&gt;", text);
        Assert.DoesNotContain("<@here>", text);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, true)]
    [InlineData(HttpStatusCode.TooManyRequests, true)]
    [InlineData(HttpStatusCode.BadRequest, false)]
    [InlineData(HttpStatusCode.NotFound, false)]
    public async Task FailedWebhooksAreRetriedOnlyForTransientStatuses(HttpStatusCode status, bool retryable)
    {
        NotificationSendResult result = await Senders(new RecordingHandler(status)).SendAsync(
            Endpoint(NotificationEndpointKind.Discord), Payload(), TestContext.Current.CancellationToken);
        Assert.Equal(new NotificationSendResult(false, retryable, (int)status, $"HTTP {(int)status}"), result);
    }

    [Fact]
    public async Task PlainHttpAndCredentialUrlsAreNeverCalled()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK);
        foreach (string url in new[] { "http://hooks.example.com/x", "https://user:pass@hooks.example.com/x" })
        {
            NotificationSendResult result = await Senders(handler).SendAsync(
                Endpoint(NotificationEndpointKind.Slack) with { UrlFile = Secret("bad", url) },
                Payload(), TestContext.Current.CancellationToken);
            Assert.False(result.Delivered);
        }
        Assert.Empty(handler.Requests);
    }

    private NotificationSenders Senders(RecordingHandler handler) =>
        new(new SingleClientFactory(handler), new NotificationOptions());

    private NotificationEndpointOptions Endpoint(NotificationEndpointKind kind) => new()
    {
        Name = kind.ToString().ToLowerInvariant(), Kind = kind, TenantId = "tenant-a",
        UrlFile = Secret(kind.ToString(), "https://hooks.example.com/x")
    };

    private static CaseNotificationPayload Payload() => new("CaseOpened", Guid.NewGuid(), "tenant-a",
        "test", "game", Guid.NewGuid(), "Wall hack <@here>", "Open", "Integrity", "policy", "1",
        null, null, DateTimeOffset.UtcNow, "https://console.example.com/?case=x");

    private string Secret(string name, string value) => Secret(name, Encoding.UTF8.GetBytes(value));

    private string Secret(string name, byte[] value)
    {
        string path = Path.Combine(_directory, name + Guid.NewGuid().ToString("N"));
        File.WriteAllBytes(path, value);
        return path;
    }

    private sealed class SingleClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class RecordingHandler(HttpStatusCode status) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(status);
        }
    }
}
