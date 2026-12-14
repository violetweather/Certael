extern alias consolebff;

using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ConsoleSecurityHeaders = consolebff::ConsoleSecurityHeaders;

namespace Certael.Server.Tests;

public sealed class ConsoleSecurityHeaderTests
{
    [Theory]
    [InlineData("/", HttpStatusCode.OK)]                    // index.html through the default-file rewrite
    [InlineData("/index.html", HttpStatusCode.OK)]          // static file
    [InlineData("/assets/app.js", HttpStatusCode.OK)]       // static asset
    [InlineData("/cases/42", HttpStatusCode.OK)]            // client route served by the fallback
    [InlineData("/api/value", HttpStatusCode.OK)]           // endpoint
    [InlineData("/api/failure", HttpStatusCode.InternalServerError)] // response rebuilt by the exception handler
    public async Task EveryConsoleResponseCarriesTheSecurityHeaders(string path, HttpStatusCode expected)
    {
        string root = Directory.CreateTempSubdirectory("certael-console-headers").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "assets"));
            await File.WriteAllTextAsync(Path.Combine(root, "index.html"), "<!doctype html><title>console</title>",
                TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(root, "assets", "app.js"), "export {};",
                TestContext.Current.CancellationToken);

            WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ContentRootPath = root,
                WebRootPath = root,
                EnvironmentName = "Production",
            });
            builder.WebHost.UseTestServer();
            builder.Services.AddProblemDetails();
            await using WebApplication app = builder.Build();
            // The same order as the console BFF: headers first, then static files.
            ConsoleSecurityHeaders.UseConsoleSecurityHeaders(app);
            app.UseExceptionHandler();
            app.UseDefaultFiles();
            app.UseStaticFiles();
            app.MapGet("/api/value", () => Results.Ok(1));
            app.MapGet("/api/failure", IResult () => throw new InvalidOperationException("expected test failure"));
            app.MapFallbackToFile("index.html");
            await app.StartAsync(TestContext.Current.CancellationToken);

            using HttpResponseMessage response = await app.GetTestClient()
                .GetAsync(path, TestContext.Current.CancellationToken);

            Assert.Equal(expected, response.StatusCode);
            Assert.Equal(ConsoleSecurityHeaders.ContentSecurityPolicy,
                Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
            Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
            Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
            Assert.Equal("camera=(), microphone=(), geolocation=()",
                Assert.Single(response.Headers.GetValues("Permissions-Policy")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ThePolicyAllowsOnlySameOriginContent()
    {
        Assert.Equal("default-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'self'",
            ConsoleSecurityHeaders.ContentSecurityPolicy);
    }
}
