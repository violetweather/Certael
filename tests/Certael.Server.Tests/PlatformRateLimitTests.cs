using System.Security.Claims;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Certael.Server.Tests;

public sealed class PlatformRateLimitTests
{
    [Fact]
    public void UpgradingWithoutSettingsAddsNoGlobalQuota()
    {
        using var factory = new WebApplicationFactory<Program>();
        Assert.Null(Options(factory).GlobalLimiter);
    }

    [Theory]
    [InlineData("0", "0")]
    [InlineData("-1", "0")]
    public void DisabledBucketsDoNotInstallALimiter(string tenant, string identity)
    {
        using var factory = Host(tenant, identity);
        Assert.Null(Options(factory).GlobalLimiter);
    }

    [Theory]
    [InlineData("1", "0", false)]
    [InlineData("0", "1", true)]
    [InlineData("2", "1", true)]
    public void EnabledBucketsRespectTenantAndIdentityBoundaries(
        string tenant, string identity, bool secondServerAllowed)
    {
        using var factory = Host(tenant, identity);
        using var limiter = Options(factory).GlobalLimiter;
        Assert.NotNull(limiter);
        bool Acquire(string studio, string server)
        {
            var http = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim("tenant_id", studio), new Claim("sub", server)], "test"))
            };
            using var lease = limiter.AttemptAcquire(http);
            return lease.IsAcquired;
        }
        Assert.True(Acquire("studio-a", "one"));
        Assert.Equal(secondServerAllowed, Acquire("studio-a", "two"));
        Assert.False(Acquire("studio-a", "one"));
        Assert.True(Acquire("studio-b", "one"));
        using var anonymous = limiter.AttemptAcquire(new DefaultHttpContext());
        Assert.True(anonymous.IsAcquired);
    }

    private static WebApplicationFactory<Program> Host(string tenant, string identity) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseSetting("RateLimiting:TenantPermitsPerMinute", tenant)
            .UseSetting("RateLimiting:IdentityPermitsPerMinute", identity));

    private static RateLimiterOptions Options(WebApplicationFactory<Program> factory) =>
        factory.Services.GetRequiredService<IOptions<RateLimiterOptions>>().Value;
}
