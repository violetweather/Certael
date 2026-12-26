extern alias certaelcli;
using System.Text.Json;

namespace Certael.Server.Tests;

public class RuleTrialTests
{
    [Fact]
    public async Task TrialReportsOnlyAggregateOutcomesAndRefusesCrossTenantData()
    {
        var ct = TestContext.Current.CancellationToken;
        string file = Path.Combine(AppContext.BaseDirectory, "fixtures", "inventory.yaml");
        string baseline = await File.ReadAllTextAsync(file, ct);
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string candidate = Path.Combine(dir.FullName, "candidate.yaml");
            string events = Path.Combine(dir.FullName, "input.json");
            await File.WriteAllTextAsync(candidate, baseline.Replace("constant: 100", "constant: 5"), ct);
            string play = """
                {"tenant":"example-tenant","game":"example","environment":"development",
                "events":[{"action":"inventory.craft","label":"legitimate",
                "request":{"private":"sample-secret","quantity":10,"expected_revision":2},
                "state":{"inventory":{"revision":2}}}]}
                """;
            using var output = new StringWriter();
            using var errors = new StringWriter();
            async Task<int> Compare(string json)
            {
                await File.WriteAllTextAsync(events, json, ct);
                return await certaelcli::CertaelCli.RunAsync(
                    ["rules", "compare", file, candidate, events], output, errors);
            }
            Assert.Equal(0, await Compare(play));
            Assert.DoesNotContain("sample-secret", output.ToString());
            using var report = JsonDocument.Parse(output.ToString());
            Assert.Equal(1, report.RootElement.GetProperty("groups").GetProperty("legitimate").GetProperty("added").GetInt32());
            Assert.Equal(1, await Compare(play.Replace("expected_revision", "missing")));
            Assert.Equal(2, await Compare(play.Replace("example-tenant", "other")));
        }
        finally { dir.Delete(true); }
    }
}
