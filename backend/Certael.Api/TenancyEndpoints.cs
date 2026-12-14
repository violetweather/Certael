using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Certael.Persistence.Postgres;
using Microsoft.AspNetCore.Mvc;
using Certael.Server.Audit;

namespace Certael.Api;

/// <summary>
/// Tenant, game, and environment registry. Tenant-level routes manage the caller's
/// own tenant. Platform routes can create or disable any tenant, but only for a
/// caller whose tenant claim equals <c>Tenancy:PlatformTenantId</c>.
/// </summary>
public static class TenancyEndpoints
{
    public static IEndpointRouteBuilder MapTenancyEndpoints(this IEndpointRouteBuilder endpoints,
        IConfiguration configuration)
    {
        string? platformTenant = configuration["Tenancy:PlatformTenantId"];
        RouteGroupBuilder group = endpoints.MapGroup("/v1/admin/tenancy")
            .RequireAuthorization().RequireRateLimiting("administration").RequirePostgres();

        group.MapGet("/", async (string tenantId, string environmentId, HttpContext http,
            [FromServices] PostgresTenancyStore store, CancellationToken cancellationToken) =>
        {
            IResult? denied = OperatorEndpoints.Authorize(http, "tenancy:read", tenantId, environmentId);
            return denied ?? Results.Ok(await store.SnapshotAsync(tenantId, cancellationToken));
        });

        group.MapPut("/games/{gameId}", async (string gameId, GameUpsertRequest request,
            HttpContext http, [FromServices] PostgresTenancyStore store, IAuditStore audit,
            CancellationToken cancellationToken) =>
        {
            IResult? denied = OperatorEndpoints.Authorize(http, "tenancy:write",
                request.TenantId, request.EnvironmentId);
            if (denied is not null) return denied;
            if (!OperatorEndpoints.ValidReason(request.Reason))
                return Results.BadRequest(new { error = "INVALID_REASON" });
            try
            {
                GameRecord? result = await store.UpsertGameAsync(request.TenantId, gameId,
                    request.DisplayName, request.Enabled, request.ExpectedVersion,
                    OperatorEndpoints.Subject(http), cancellationToken);
                await AuditAsync(audit, http, request.TenantId, request.EnvironmentId,
                    "tenancy.game.upsert", "game", gameId, request.Reason, result is not null,
                    result is null ? null : $"{result.GameId}|{result.Enabled}|{result.Version}",
                    cancellationToken);
                return result is null
                    ? Results.Conflict(new { error = "TENANCY_VERSION_CONFLICT" })
                    : Results.Ok(result);
            }
            catch (TenancyException exception)
            {
                return Results.BadRequest(new { error = "INVALID_TENANCY_REQUEST", detail = exception.Message });
            }
        });

        group.MapPut("/environments/{targetEnvironmentId}", async (string targetEnvironmentId,
            EnvironmentUpsertRequest request, HttpContext http, [FromServices] PostgresTenancyStore store,
            IAuditStore audit, CancellationToken cancellationToken) =>
        {
            IResult? denied = OperatorEndpoints.Authorize(http, "tenancy:write",
                request.TenantId, request.EnvironmentId);
            if (denied is not null) return denied;
            if (!OperatorEndpoints.ValidReason(request.Reason)
                || !Enum.TryParse(request.Tier, true, out EnvironmentTier tier) || !Enum.IsDefined(tier))
                return Results.BadRequest(new { error = "INVALID_TENANCY_REQUEST" });
            try
            {
                EnvironmentRecord? result = await store.UpsertEnvironmentAsync(request.TenantId,
                    targetEnvironmentId, request.DisplayName, tier, request.Enabled,
                    request.ExpectedVersion, OperatorEndpoints.Subject(http), cancellationToken);
                await AuditAsync(audit, http, request.TenantId, request.EnvironmentId,
                    "tenancy.environment.upsert", "environment", targetEnvironmentId,
                    request.Reason, result is not null,
                    result is null ? null : $"{result.EnvironmentId}|{result.Tier}|{result.Enabled}|{result.Version}",
                    cancellationToken);
                return result is null
                    ? Results.Conflict(new { error = "TENANCY_VERSION_CONFLICT" })
                    : Results.Ok(result);
            }
            catch (TenancyException exception)
            {
                return Results.BadRequest(new { error = "INVALID_TENANCY_REQUEST", detail = exception.Message });
            }
        });

        group.MapPut("/bindings/{gameId}/{targetEnvironmentId}", async (string gameId,
            string targetEnvironmentId, BindingUpsertRequest request, HttpContext http,
            [FromServices] PostgresTenancyStore store, IAuditStore audit, CancellationToken cancellationToken) =>
        {
            IResult? denied = OperatorEndpoints.Authorize(http, "tenancy:write",
                request.TenantId, request.EnvironmentId);
            if (denied is not null) return denied;
            if (!OperatorEndpoints.ValidReason(request.Reason))
                return Results.BadRequest(new { error = "INVALID_REASON" });
            try
            {
                GameEnvironmentRecord? result = await store.SetBindingAsync(request.TenantId,
                    gameId, targetEnvironmentId, request.Enabled, request.ExpectedVersion,
                    OperatorEndpoints.Subject(http), cancellationToken);
                await AuditAsync(audit, http, request.TenantId, request.EnvironmentId,
                    "tenancy.binding.upsert", "game-environment", $"{gameId}/{targetEnvironmentId}",
                    request.Reason, result is not null,
                    result is null ? null : $"{result.Enabled}|{result.Version}", cancellationToken);
                return result is null
                    ? Results.Conflict(new { error = "TENANCY_VERSION_CONFLICT" })
                    : Results.Ok(result);
            }
            catch (TenancyException exception)
            {
                return Results.BadRequest(new { error = "INVALID_TENANCY_REQUEST", detail = exception.Message });
            }
        });

        RouteGroupBuilder platform = endpoints.MapGroup("/v1/platform/tenants")
            .RequireAuthorization().RequireRateLimiting("administration").RequirePostgres();

        platform.MapGet("/", async (string tenantId, string environmentId, HttpContext http,
            [FromServices] PostgresTenancyStore store, CancellationToken cancellationToken) =>
        {
            IResult? denied = AuthorizePlatform(http, platformTenant, tenantId, environmentId);
            return denied ?? Results.Ok(await store.ListTenantsAsync(cancellationToken));
        });

        platform.MapPut("/{targetTenantId}", async (string targetTenantId,
            TenantUpsertRequest request, HttpContext http, [FromServices] PostgresTenancyStore store,
            IAuditStore audit, CancellationToken cancellationToken) =>
        {
            IResult? denied = AuthorizePlatform(http, platformTenant, request.TenantId,
                request.EnvironmentId);
            if (denied is not null) return denied;
            if (!OperatorEndpoints.ValidReason(request.Reason))
                return Results.BadRequest(new { error = "INVALID_REASON" });
            if (!request.Enabled && string.Equals(targetTenantId, platformTenant, StringComparison.Ordinal))
                return Results.BadRequest(new { error = "PLATFORM_TENANT_CANNOT_BE_DISABLED" });
            try
            {
                TenantRecord result = await store.UpsertTenantAsync(targetTenantId,
                    request.DisplayName, request.Enabled, request.EventProcessingEnabled,
                    request.AnalyticsProcessingEnabled, OperatorEndpoints.Subject(http),
                    cancellationToken);
                await AuditAsync(audit, http, request.TenantId, request.EnvironmentId,
                    "platform.tenant.upsert", "tenant", targetTenantId, request.Reason, true,
                    $"{result.TenantId}|{result.Enabled}|{result.EventProcessingEnabled}|{result.AnalyticsProcessingEnabled}",
                    cancellationToken);
                return Results.Ok(result);
            }
            catch (TenancyException exception)
            {
                return Results.BadRequest(new { error = "INVALID_TENANCY_REQUEST", detail = exception.Message });
            }
        });
        return endpoints;
    }

    private static IResult? AuthorizePlatform(HttpContext http, string? platformTenant,
        string tenantId, string environmentId)
    {
        if (string.IsNullOrWhiteSpace(platformTenant)) return Results.NotFound();
        IResult? denied = OperatorEndpoints.Authorize(http, "platform:tenants", tenantId, environmentId);
        if (denied is not null) return denied;
        return string.Equals(tenantId, platformTenant, StringComparison.Ordinal)
            ? null : Results.Forbid();
    }

    private static ValueTask AuditAsync(IAuditStore audit, HttpContext http, string tenantId,
        string environmentId, string operation, string resourceType, string resourceId,
        string reason, bool succeeded, string? afterState, CancellationToken cancellationToken)
    {
        string subject = http.User.FindFirstValue("sub") ?? "unknown";
        string? afterDigest = afterState is null ? null : Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(afterState))).ToLowerInvariant();
        return audit.AppendAsync(new AuditEvent(Guid.NewGuid(), tenantId, environmentId, subject,
            operation, resourceType, resourceId.Length <= 256 ? resourceId : resourceId[..256],
            reason, null, afterDigest, http.TraceIdentifier, DateTimeOffset.UtcNow, succeeded,
            http.Connection.RemoteIpAddress?.ToString(), subject), cancellationToken);
    }
}

public sealed record GameUpsertRequest(string TenantId, string EnvironmentId,
    string DisplayName, bool Enabled, long ExpectedVersion, string Reason);

public sealed record EnvironmentUpsertRequest(string TenantId, string EnvironmentId,
    string DisplayName, string Tier, bool Enabled, long ExpectedVersion, string Reason);

public sealed record BindingUpsertRequest(string TenantId, string EnvironmentId,
    bool Enabled, long ExpectedVersion, string Reason);

public sealed record TenantUpsertRequest(string TenantId, string EnvironmentId,
    string? DisplayName, bool Enabled, bool EventProcessingEnabled,
    bool AnalyticsProcessingEnabled, string Reason);
