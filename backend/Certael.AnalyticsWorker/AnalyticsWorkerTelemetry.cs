using System.Diagnostics.Metrics;

namespace Certael.AnalyticsWorker;

internal static class AnalyticsWorkerTelemetry
{
    private static readonly Meter Meter = new("Certael.AnalyticsWorker", "1.0.0");
    private static readonly Counter<long> Findings = Meter.CreateCounter<long>("certael.analytics.findings");
    private static readonly Counter<long> CaseEscalations = Meter.CreateCounter<long>("certael.analytics.case_escalations");

    public static void RecordFindings(string analysis, string tenantId, string profileStage, int count) =>
        Findings.Add(count, new KeyValuePair<string, object?>("certael.analysis", analysis),
            new KeyValuePair<string, object?>("certael.tenant", tenantId),
            new KeyValuePair<string, object?>("certael.profile_stage", profileStage));

    public static void RecordCaseEscalation(string analysis, string tenantId) =>
        CaseEscalations.Add(1, new KeyValuePair<string, object?>("certael.analysis", analysis),
            new KeyValuePair<string, object?>("certael.tenant", tenantId));
}
