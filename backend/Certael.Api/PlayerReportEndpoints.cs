using System.Security.Claims;
using Certael.Persistence.Postgres;
using Microsoft.AspNetCore.Mvc;
using Certael.Server.Audit;
using Certael.Server.Cases;
using Certael.Server.Evidence;
using Certael.Server.Reports;

namespace Certael.Api;

/// <summary>
/// Player reports enter Certael only through an authenticated game server. When
/// enough distinct reporters accuse one player inside the policy window, Certael
/// opens (or extends) a manual-review case. Reports never restrict anyone directly.
/// </summary>
public static class PlayerReportEndpoints
{
    public static IEndpointRouteBuilder MapPlayerReportEndpoints(this IEndpointRouteBuilder endpoints,
        IConfiguration configuration)
    {
        bool autoEscalate = configuration.GetValue("PlayerReports:AutoEscalate", true);
        var policy = new PlayerReportEscalationPolicy(
            configuration["PlayerReports:PolicyId"] ?? "default",
            configuration["PlayerReports:PolicyVersion"] ?? "1",
            configuration.GetValue("PlayerReports:EscalationThreshold", 5),
            TimeSpan.FromHours(Math.Clamp(configuration.GetValue("PlayerReports:EscalationWindowHours", 24), 1, 720)));
        policy.Validate();

        RouteGroupBuilder group = endpoints.MapGroup("/v1/player-reports").RequirePostgres();

        group.MapPost("/", async (PlayerReportRequest request,
            HttpContext http, [FromServices] PostgresPlayerReportStore reports, IEvidenceStore evidence,
            ICaseStore cases, TimeProvider clock, CancellationToken cancellationToken) =>
        {
            IResult? denied = OperatorEndpoints.Authorize(http, "player-reports:submit",
                request.TenantId, request.EnvironmentId);
            if (denied is not null) return denied;
            PlayerReportSubmissionResult result;
            try
            {
                result = await reports.SubmitAsync(new PlayerReportSubmission(request.TenantId,
                    request.GameId, request.EnvironmentId, request.ReportedSubject,
                    request.ReporterSubject, OperatorEndpoints.Optional(request.MatchId),
                    request.Category, string.IsNullOrWhiteSpace(request.Description) ? null : request.Description,
                    OperatorEndpoints.Subject(http)), policy.Window, cancellationToken);
            }
            catch (PlayerReportException)
            {
                return Results.BadRequest(new { error = "INVALID_PLAYER_REPORT" });
            }
            Guid? caseId = null;
            if (autoEscalate && !result.Duplicate
                && result.DistinctReportersInWindow >= policy.DistinctReporterThreshold
                && result.OpenReportsInWindow.Count > 0)
            {
                EvidenceBundle bundle = PlayerReportEvidence.Build(request.TenantId,
                    request.GameId, request.EnvironmentId, request.ReportedSubject,
                    result.OpenReportsInWindow.Select(value => new PlayerReportEvidenceInput(
                        value.ReportId, value.Category, value.MatchId, value.ReporterDigest,
                        value.CreatedAt)).ToArray(), policy, new VerdictEngine(clock));
                if (bundle.Verdict.Recommendation == VerdictRecommendation.RecommendManualReview)
                {
                    await evidence.SaveAsync(bundle, cancellationToken);
                    CaseSummary? opened = await cases.OpenOrUpdateAsync(bundle,
                        "Player reports: repeated reports from distinct players",
                        $"{result.DistinctReportersInWindow} distinct reporters within {policy.Window.TotalHours:0} hours. " +
                        "Player reports are untrusted claims; confirm with authoritative evidence before acting.",
                        "certael-player-reports", TimeSpan.FromHours(24), cancellationToken);
                    if (opened is not null)
                    {
                        caseId = opened.CaseId;
                        await reports.EscalateAsync(request.TenantId,
                            result.OpenReportsInWindow.Select(value => value.ReportId).ToArray(),
                            opened.CaseId, "certael-player-reports",
                            "Distinct-reporter threshold reached.", cancellationToken);
                    }
                }
            }
            return Results.Ok(new
            {
                reportId = result.Report.ReportId,
                duplicate = result.Duplicate,
                escalated = caseId is not null,
                caseId
            });
        }).RequireAuthorization().RequireRateLimiting("service-operations");

        group.MapGet("/", async (string tenantId, string environmentId,
            string? state, string? gameId, string? reportedSubject, string? category,
            string? cursor, int? pageSize, HttpContext http, [FromServices] PostgresPlayerReportStore reports,
            CancellationToken cancellationToken) =>
        {
            IResult? denied = OperatorEndpoints.Authorize(http, "player-reports:read",
                tenantId, environmentId);
            if (denied is not null) return denied;
            PlayerReportState? parsed = null;
            if (state is not null)
            {
                if (!Enum.TryParse(state, true, out PlayerReportState value) || !Enum.IsDefined(value))
                    return Results.BadRequest(new { error = "INVALID_REPORT_STATE" });
                parsed = value;
            }
            try
            {
                return Results.Ok(await reports.SearchAsync(new PlayerReportQuery(tenantId,
                    environmentId, parsed, OperatorEndpoints.Optional(gameId),
                    OperatorEndpoints.Optional(reportedSubject), OperatorEndpoints.Optional(category),
                    cursor, pageSize ?? 50), cancellationToken));
            }
            catch (ArgumentException) { return Results.BadRequest(new { error = "INVALID_CURSOR" }); }
        }).RequireAuthorization().RequireRateLimiting("administration");

        group.MapPost("/{reportId:guid}/triage", async (Guid reportId,
            PlayerReportTriageRequest request, HttpContext http, [FromServices] PostgresPlayerReportStore reports,
            ICaseStore cases, IAuditStore audit, CancellationToken cancellationToken) =>
        {
            IResult? denied = OperatorEndpoints.Authorize(http, "player-reports:triage",
                request.TenantId, request.EnvironmentId);
            if (denied is not null) return denied;
            if (!OperatorEndpoints.ValidReason(request.Reason)
                || !Enum.TryParse(request.State, true, out PlayerReportState target)
                || target == PlayerReportState.Open || !Enum.IsDefined(target))
                return Results.BadRequest(new { error = "INVALID_REPORT_TRIAGE" });
            if (target == PlayerReportState.Escalated)
            {
                if (request.CaseId is null)
                    return Results.BadRequest(new { error = "ESCALATION_REQUIRES_CASE" });
                CaseDetail? linked = await cases.FindAsync(request.TenantId, request.CaseId.Value,
                    cancellationToken);
                if (linked is null || linked.Case.EnvironmentId != request.EnvironmentId)
                    return Results.NotFound(new { error = "CASE_NOT_FOUND" });
            }
            string subject = OperatorEndpoints.Subject(http);
            PlayerReport? result = await reports.TriageAsync(request.TenantId,
                request.EnvironmentId, reportId, target,
                target == PlayerReportState.Escalated ? request.CaseId : null, subject,
                request.Reason, cancellationToken);
            await audit.AppendAsync(new AuditEvent(Guid.NewGuid(), request.TenantId,
                request.EnvironmentId, subject, "player-report.triage", "player-report",
                reportId.ToString("N"), request.Reason, null, result is null ? null : target.ToString(),
                http.TraceIdentifier, DateTimeOffset.UtcNow, result is not null,
                http.Connection.RemoteIpAddress?.ToString(),
                http.User.FindFirstValue("sub") ?? "unknown"), cancellationToken);
            return result is null
                ? Results.Conflict(new { error = "REPORT_ALREADY_TRIAGED" })
                : Results.Ok(result);
        }).RequireAuthorization().RequireRateLimiting("administration");

        return endpoints;
    }
}

public sealed record PlayerReportRequest(string TenantId, string GameId, string EnvironmentId,
    string ReportedSubject, string ReporterSubject, string? MatchId, string Category,
    string? Description);

public sealed record PlayerReportTriageRequest(string TenantId, string EnvironmentId,
    string State, Guid? CaseId, string Reason);
