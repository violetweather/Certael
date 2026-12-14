using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Certael.Server.Actions;
using Certael.Server.Evidence;

namespace Certael.Server.Reports;

public sealed record PlayerReportEvidenceInput(
    Guid ReportId, string Category, string? MatchId, string ReporterDigest,
    DateTimeOffset CreatedAt);

/// <summary>
/// Deployment-configured escalation policy for player reports. Reports are untrusted
/// client claims: the verdict engine caps them, so the strongest outcome is a manual
/// review case. They can never justify an automatic restriction on their own.
/// </summary>
public sealed record PlayerReportEscalationPolicy(
    string PolicyId, string PolicyVersion, int DistinctReporterThreshold, TimeSpan Window)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(PolicyId) || PolicyId.Length > 96
            || !PolicyId.All(character => char.IsAsciiLetterOrDigit(character)
                || character is '.' or '_' or '-')
            || string.IsNullOrWhiteSpace(PolicyVersion) || PolicyVersion.Length > 32
            || DistinctReporterThreshold is < 2 or > 1000
            || Window <= TimeSpan.Zero || Window > TimeSpan.FromDays(30))
            throw new ArgumentException("Player report escalation policy is invalid.");
    }

    /// <summary>Per-report risk so that the threshold reaches the manual-review band (50).</summary>
    public int RiskPerReport => Math.Clamp((int)Math.Ceiling(50d / DistinctReporterThreshold), 1, 30);

    public byte[] Digest() => SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\0',
        "certael.player-report.policy.v1", PolicyId, PolicyVersion,
        DistinctReporterThreshold.ToString(CultureInfo.InvariantCulture),
        ((long)Window.TotalSeconds).ToString(CultureInfo.InvariantCulture))));
}

public static class PlayerReportEvidence
{
    public const string RulePrefix = "player-report.";

    public static EvidenceBundle Build(string tenantId, string gameId, string environmentId,
        string reportedSubject, IReadOnlyCollection<PlayerReportEvidenceInput> reports,
        PlayerReportEscalationPolicy policy, VerdictEngine engine)
    {
        policy.Validate();
        if (reports.Count == 0) throw new ArgumentException("At least one report is required.", nameof(reports));
        byte[] policyDigest = policy.Digest();
        string sessionId = "player-reports-" + Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes($"{tenantId}\0{gameId}\0{environmentId}\0{reportedSubject}")))
            .ToLowerInvariant()[..32];
        ImmutableArray<Finding> findings = reports.OrderBy(value => value.ReportId).Select(report =>
        {
            var fields = ImmutableArray.CreateBuilder<EvidenceField>();
            fields.Add(new EvidenceField("report_id", report.ReportId.ToString("N"), Provenance.CertaelDerived));
            fields.Add(new EvidenceField("report_category", report.Category, Provenance.ClientClaim));
            fields.Add(new EvidenceField("reporter_digest", report.ReporterDigest, Provenance.CertaelDerived));
            fields.Add(new EvidenceField("reported_at", report.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
                Provenance.CertaelDerived));
            if (report.MatchId is not null)
                fields.Add(new EvidenceField("match_id", report.MatchId, Provenance.GameServerObservation));
            byte[] identity = SHA256.HashData(policyDigest.Concat(report.ReportId.ToByteArray()).ToArray());
            return new Finding(GuidFromDigest(identity), tenantId, gameId, environmentId, sessionId,
                reportedSubject, RulePrefix + report.Category, policy.PolicyVersion, policyDigest, null,
                SignalFamily.DeveloperReport, FindingTrust.ClientOnly, policy.RiskPerReport, 0.2,
                report.CreatedAt, fields.ToImmutable());
        }).ToImmutableArray();
        Verdict verdict = engine.Evaluate(findings);
        EvidenceBundle bundle = EvidenceReplay.Create(verdict, findings);
        return bundle with
        {
            SignedPolicyId = "player-reports:" + policy.PolicyId,
            SignedPolicyVersion = policy.PolicyVersion
        };
    }

    private static Guid GuidFromDigest(ReadOnlySpan<byte> digest)
    {
        Span<byte> bytes = stackalloc byte[16];
        digest[..16].CopyTo(bytes);
        bytes[6] = (byte)((bytes[6] & 0x0f) | 0x80);
        bytes[8] = (byte)((bytes[8] & 0x3f) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }
}
