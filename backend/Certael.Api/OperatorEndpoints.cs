using System.Security.Claims;
using Certael.Api.Security;
using Certael.Persistence.Postgres;
using Microsoft.AspNetCore.Mvc;
using Certael.Server.Audit;
using Certael.Server.Configuration;
using Certael.Server.Actions;

namespace Certael.Api;

/// <summary>
/// Read-only operator views that back the console screens. Every route is bound to
/// the caller's tenant and environment claims and to an explicit read scope.
/// </summary>
public static class OperatorEndpoints
{
    public static IEndpointRouteBuilder MapOperatorEndpoints(this IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder group = endpoints.MapGroup("/v1").RequirePostgres();
        group.MapGet("/overview", async (string tenantId, string environmentId,
            HttpContext http, [FromServices] PostgresOperatorReadStore store, CancellationToken cancellationToken) =>
        {
            IResult? denied = Authorize(http, "overview:read", tenantId, environmentId);
            return denied ?? Results.Ok(await store.OverviewAsync(tenantId, environmentId,
                cancellationToken));
        }).RequireAuthorization().RequireRateLimiting("administration");

        group.MapGet("/economy/findings", async (string tenantId, string environmentId,
            string? gameId, string? ruleId, string? profileStage, string? cursor, int? pageSize,
            HttpContext http, [FromServices] PostgresOperatorReadStore store, CancellationToken cancellationToken) =>
        {
            IResult? denied = Authorize(http, "economy:read", tenantId, environmentId);
            if (denied is not null) return denied;
            if (profileStage is not null && profileStage is not ("Shadow" or "Canary" or "Enforced" or "RolledBack"))
                return Results.BadRequest(new { error = "INVALID_PROFILE_STAGE" });
            try
            {
                return Results.Ok(await store.EconomyFindingsAsync(tenantId, environmentId,
                    Optional(gameId), Optional(ruleId), profileStage, cursor, pageSize ?? 50,
                    cancellationToken));
            }
            catch (ArgumentException) { return Results.BadRequest(new { error = "INVALID_CURSOR" }); }
        }).RequireAuthorization().RequireRateLimiting("administration");

        group.MapGet("/relationships/findings", async (string tenantId,
            string environmentId, string? gameId, string? ruleId, string? cursor, int? pageSize,
            HttpContext http, [FromServices] PostgresOperatorReadStore store, CancellationToken cancellationToken) =>
        {
            IResult? denied = Authorize(http, "economy:read", tenantId, environmentId);
            if (denied is not null) return denied;
            try
            {
                return Results.Ok(await store.RelationshipFindingsAsync(tenantId, environmentId,
                    Optional(gameId), Optional(ruleId), cursor, pageSize ?? 50, cancellationToken));
            }
            catch (ArgumentException) { return Results.BadRequest(new { error = "INVALID_CURSOR" }); }
        }).RequireAuthorization().RequireRateLimiting("administration");

        group.MapGet("/relationships/graph", async (string tenantId, string gameId,
            string environmentId, string? playerSubject, int? days, int? maximumEdges,
            HttpContext http, [FromServices] PostgresOperatorReadStore store, CancellationToken cancellationToken) =>
        {
            IResult? denied = Authorize(http, "economy:read", tenantId, environmentId);
            if (denied is not null) return denied;
            if (!ValidIdentifier(gameId) || (playerSubject is not null && !ValidSubject(playerSubject)))
                return Results.BadRequest(new { error = "INVALID_GRAPH_QUERY" });
            return Results.Ok(await store.RelationshipGraphAsync(tenantId, gameId, environmentId,
                Optional(playerSubject), days ?? 30, maximumEdges ?? 200, cancellationToken));
        }).RequireAuthorization().RequireRateLimiting("administration");

        group.MapGet("/admin/agent-policies", async (string tenantId,
            string environmentId, string? gameId, HttpContext http,
            [FromServices] PostgresOperatorReadStore store, CancellationToken cancellationToken) =>
        {
            IResult? denied = Authorize(http, "agent-policies:read", tenantId, environmentId);
            return denied ?? Results.Ok(await store.AgentPoliciesAsync(tenantId, environmentId,
                Optional(gameId), cancellationToken));
        }).RequireAuthorization().RequireRateLimiting("administration");

        group.MapGet("/admin/agent-builds", async (string tenantId, string environmentId,
            string? gameId, bool? includeRevoked, HttpContext http,
            [FromServices] PostgresOperatorReadStore store, CancellationToken cancellationToken) =>
        {
            IResult? denied = Authorize(http, "agent-builds:read", tenantId, environmentId);
            return denied ?? Results.Ok(await store.AgentBuildsAsync(tenantId, environmentId,
                Optional(gameId), includeRevoked ?? true, cancellationToken));
        }).RequireAuthorization().RequireRateLimiting("administration");

        group.MapGet("/admin/configurations", async (string tenantId,
            string environmentId, string? kind, string? gameId, HttpContext http,
            [FromServices] PostgresOperatorReadStore store, CancellationToken cancellationToken) =>
        {
            IResult? denied = Authorize(http, "configurations:read", tenantId, environmentId);
            if (denied is not null) return denied;
            SignedConfigurationKind? parsed = null;
            if (kind is not null)
            {
                if (!Enum.TryParse(kind, true, out SignedConfigurationKind value) || !Enum.IsDefined(value))
                    return Results.BadRequest(new { error = "INVALID_CONFIGURATION_KIND" });
                parsed = value;
            }
            return Results.Ok(await store.SignedConfigurationsAsync(tenantId, environmentId,
                parsed, Optional(gameId), cancellationToken));
        }).RequireAuthorization().RequireRateLimiting("administration");

        group.MapGet("/admin/sessions", async (string tenantId, string environmentId,
            string? playerSubject, string? sessionId, string? matchId, string? gameId,
            string? buildId, bool? activeOnly, string? cursor, int? pageSize, HttpContext http,
            [FromServices] PostgresOperatorReadStore store, CancellationToken cancellationToken) =>
        {
            IResult? denied = Authorize(http, "sessions:read", tenantId, environmentId);
            if (denied is not null) return denied;
            try
            {
                return Results.Ok(await store.SessionsAsync(new SessionSearchQuery(tenantId,
                    environmentId, Optional(playerSubject), Optional(sessionId), Optional(matchId),
                    Optional(gameId), Optional(buildId), activeOnly ?? false, cursor,
                    pageSize ?? 50), cancellationToken));
            }
            catch (ArgumentException) { return Results.BadRequest(new { error = "INVALID_CURSOR" }); }
        }).RequireAuthorization().RequireRateLimiting("administration");

        group.MapPost("/admin/sessions/{sessionId}/revoke", async (string sessionId,
            OperatorSessionRevokeRequest request, HttpContext http,
            ISessionAuthorizationStore sessions, ISessionAuthorizationWriter writer,
            IAuditStore audit, TimeProvider clock, CancellationToken cancellationToken) =>
        {
            IResult? denied = Authorize(http, "sessions:revoke:operator", request.TenantId,
                request.EnvironmentId);
            if (denied is not null) return denied;
            if (!ValidReason(request.Reason)) return Results.BadRequest(new { error = "INVALID_REASON" });
            SessionAuthorization? session = await sessions.FindAsync(request.TenantId, sessionId,
                cancellationToken);
            if (session is null || session.EnvironmentId != request.EnvironmentId)
                return Results.NotFound();
            DateTimeOffset now = clock.GetUtcNow();
            bool revoked = await writer.RevokeAsync(request.TenantId, sessionId,
                session.AuthoritativeServerId, now, cancellationToken);
            string subject = Subject(http);
            await audit.AppendAsync(new AuditEvent(Guid.NewGuid(), request.TenantId,
                request.EnvironmentId, subject, "session.revoke.operator", "session", sessionId,
                request.Reason, null, null, http.TraceIdentifier, now, revoked,
                http.Connection.RemoteIpAddress?.ToString(), subject), cancellationToken);
            Certael.Server.Diagnostics.CertaelTelemetry.RecordSession("revoke_operator",
                revoked ? "accepted" : "conflict", request.TenantId, request.EnvironmentId);
            return revoked ? Results.NoContent() : Results.Conflict(new { error = "SESSION_NOT_ACTIVE" });
        }).RequireAuthorization().RequireRateLimiting("administration");

        group.MapGet("/audit/page", async (string tenantId, string environmentId,
            string? operation, string? operatorSubject, string? resourceType, bool? succeeded,
            string? cursor, int? pageSize, HttpContext http, [FromServices] PostgresOperatorReadStore store,
            CancellationToken cancellationToken) =>
        {
            IResult? denied = Authorize(http, "audit:read", tenantId, environmentId);
            if (denied is not null) return denied;
            if ((operation is not null && operation.Length > 64)
                || (operatorSubject is not null && operatorSubject.Length > 128)
                || (resourceType is not null && resourceType.Length > 64))
                return Results.BadRequest(new { error = "INVALID_AUDIT_QUERY" });
            try
            {
                return Results.Ok(await store.AuditAsync(new AuditSearchQuery(tenantId,
                    environmentId, Optional(operation), Optional(operatorSubject),
                    Optional(resourceType), succeeded, cursor, pageSize ?? 50), cancellationToken));
            }
            catch (ArgumentException) { return Results.BadRequest(new { error = "INVALID_CURSOR" }); }
        }).RequireAuthorization().RequireRateLimiting("administration");

        group.MapGet("/notifications/deliveries", async (string tenantId,
            string environmentId, int? maximum, HttpContext http,
            [FromServices] PostgresNotificationStore store, CancellationToken cancellationToken) =>
        {
            IResult? denied = Authorize(http, "notifications:read", tenantId, environmentId);
            return denied ?? Results.Ok(await store.RecentAsync(tenantId, maximum ?? 100,
                cancellationToken));
        }).RequireAuthorization().RequireRateLimiting("administration");

        return endpoints;
    }

    /// <summary>
    /// These routes need PostgreSQL. In the in-memory Development mode they stay mapped
    /// (so the OpenAPI document is complete) and answer 503.
    /// </summary>
    internal static TBuilder RequirePostgres<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
            context.HttpContext.RequestServices.GetService<Npgsql.NpgsqlDataSource>() is null
                ? Results.Json(new { error = "REQUIRES_POSTGRES" },
                    statusCode: StatusCodes.Status503ServiceUnavailable)
                : await next(context));

    internal static IResult? Authorize(HttpContext http, string scope,
        string tenantId, string environmentId) =>
        ServiceIdentityGuard.Authorize(http.User, http.Connection.ClientCertificate,
            scope, tenantId, environmentId) switch
        {
            ServiceIdentityDecision.Unauthenticated => Results.Unauthorized(),
            ServiceIdentityDecision.Forbidden => Results.Forbid(),
            _ => null
        };

    internal static string Subject(HttpContext http) => http.User.FindFirstValue("sub")
        ?? throw new InvalidOperationException("Missing subject.");

    internal static string? Optional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal static bool ValidIdentifier(string value) => !string.IsNullOrWhiteSpace(value)
        && value.Length <= 128 && value.All(character => char.IsAsciiLetterOrDigit(character)
            || character is '.' or '_' or '-');

    internal static bool ValidSubject(string value) => !string.IsNullOrWhiteSpace(value)
        && value.Length <= 128 && value.All(character => char.IsAsciiLetterOrDigit(character)
            || character is '.' or '_' or '-' or ':');

    internal static bool ValidReason(string? value) => !string.IsNullOrWhiteSpace(value)
        && value.Length <= 512 && !value.Any(char.IsControl);
}

public sealed record OperatorSessionRevokeRequest(string TenantId, string EnvironmentId,
    string Reason);
