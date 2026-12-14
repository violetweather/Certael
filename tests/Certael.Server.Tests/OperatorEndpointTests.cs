using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Certael.Server.Tests;

public sealed class OperatorEndpointTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Scope = "tenantId=tenant-a&environmentId=test";
    private readonly WebApplicationFactory<Program> _factory;

    public OperatorEndpointTests(WebApplicationFactory<Program> factory) => _factory = factory;

    [Fact]
    public async Task OpenApiDocumentDescribesOperatorRoutesIncludingPostgresOnlyRoutes()
    {
        using HttpClient client = _factory.CreateClient();
        using HttpResponseMessage response = await client.GetAsync("/openapi/v1.json",
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        JsonElement paths = document.RootElement.GetProperty("paths");
        foreach (string path in new[] { "/v1/overview", "/v1/economy/findings",
            "/v1/relationships/graph", "/v1/admin/sessions", "/v1/audit/page",
            "/v1/notifications/deliveries", "/v1/player-reports", "/v1/admin/tenancy",
            "/v1/platform/tenants", "/v1/sessions/redeem" })
            Assert.True(paths.TryGetProperty(path, out _), $"OpenAPI is missing {path}.");
    }

    [Theory]
    [InlineData("GET", "/v1/overview?" + Scope)]
    [InlineData("GET", "/v1/economy/findings?" + Scope)]
    [InlineData("GET", "/v1/relationships/findings?" + Scope)]
    [InlineData("GET", "/v1/relationships/graph?gameId=game&" + Scope)]
    [InlineData("GET", "/v1/admin/agent-policies?" + Scope)]
    [InlineData("GET", "/v1/admin/agent-builds?" + Scope)]
    [InlineData("GET", "/v1/admin/configurations?" + Scope)]
    [InlineData("GET", "/v1/admin/sessions?" + Scope)]
    [InlineData("POST", "/v1/admin/sessions/session-a/revoke?" + Scope)]
    [InlineData("GET", "/v1/audit/page?" + Scope)]
    [InlineData("GET", "/v1/notifications/deliveries?" + Scope)]
    [InlineData("GET", "/v1/player-reports?" + Scope)]
    [InlineData("POST", "/v1/player-reports")]
    [InlineData("POST", "/v1/player-reports/00000000-0000-0000-0000-000000000001/triage")]
    [InlineData("GET", "/v1/admin/tenancy?" + Scope)]
    [InlineData("PUT", "/v1/admin/tenancy/games/game?" + Scope)]
    [InlineData("GET", "/v1/platform/tenants")]
    [InlineData("PUT", "/v1/platform/tenants/tenant-b")]
    public async Task OperatorRoutesRejectAnonymousCallers(string method, string path)
    {
        using HttpClient client = _factory.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method != "GET") request.Content = new StringContent("{}", System.Text.Encoding.UTF8,
            "application/json");
        using HttpResponseMessage response = await client.SendAsync(request,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
