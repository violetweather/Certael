using System.Security.Cryptography;
using System.Text.Json;
using Certael.Server.Rules;

// A local, aggregate-only comparison. Neither pack is installed, signed or promoted.
internal static class RuleTrial
{
    private static async Task<RulePackDocument> Read(string path)
    {
        var pack = new RulePackYamlParser().Parse(await File.ReadAllTextAsync(path));
        RulePackCompiler.Validate(pack);
        return pack;
    }

    private static object? Decode(JsonElement field) => field.ValueKind switch
    {
        JsonValueKind.Object => field.EnumerateObject().ToDictionary(x => x.Name, x => Decode(x.Value)),
        JsonValueKind.Number => field.GetDecimal(),
        JsonValueKind.True or JsonValueKind.False => field.GetBoolean(),
        JsonValueKind.String => field.GetString(),
        JsonValueKind.Null => null,
        _ => throw new JsonException("Expected scalar or object")
    };

    public static async Task<int> Compare(string baseline, string candidate, string events, TextWriter output)
    {
        var before = await Read(baseline);
        var after = await Read(candidate);
        if (before.TenantId != after.TenantId || before.EnvironmentId != after.EnvironmentId ||
            before.GameId != after.GameId || before.PackId != after.PackId)
            throw new ArgumentException("Rule packs must share a scope and pack ID.");
        if (new FileInfo(events).Length > 8 * 1024 * 1024)
            throw new ArgumentException("Maximum replay size is 8 MiB.");
        using var input = JsonDocument.Parse(await File.ReadAllBytesAsync(events),
            new JsonDocumentOptions { MaxDepth = 20, AllowDuplicateProperties = false });
        var root = input.RootElement;
        string Field(JsonElement value, string key) =>
            value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var item) &&
            item.ValueKind == JsonValueKind.String ? item.GetString()! : throw new JsonException($"Expected {key}");
        if (Field(root, "tenant") != before.TenantId || Field(root, "game") != before.GameId ||
            Field(root, "environment") != before.EnvironmentId ||
            !root.TryGetProperty("events", out var rows) || rows.ValueKind != JsonValueKind.Array ||
            rows.GetArrayLength() is < 1 or > 10000)
            throw new ArgumentException("Expected 1–10000 in-scope events.");
        var evaluator = new DeclarativeRuleEvaluator();
        var labels = new[] { "legitimate", "abuse", "unknown" };
        var groups = labels.ToDictionary(label => label, _ => new Counts());
        var oldRules = before.Rules.ToLookup(x => x.ActionType);
        var proposed = after.Rules.ToLookup(x => x.ActionType);
        int budget = 1_000_000;
        bool? Fails(IEnumerable<RulePackRule> rules, RuleEvaluationContext context)
        {
            bool any = false, failed = false;
            foreach (var rule in rules)
            {
                if (--budget < 0) throw new ArgumentException("Reduce replay batch size.");
                any = true;
                try { failed |= !evaluator.Evaluate(rule.Expression, context); }
                catch (RuleEvaluationException) { return null; }
            }
            return any ? failed : null;
        }
        foreach (var row in rows.EnumerateArray())
        {
            if (!groups.TryGetValue(Field(row, "label"), out var count))
                throw new ArgumentException("Label must be legitimate, abuse or unknown.");
            var action = Field(row, "action");
            Dictionary<string, object?> Fields(string key) =>
                row.TryGetProperty(key, out var item) && Decode(item) is Dictionary<string, object?> map
                    ? map : throw new JsonException($"Expected object for {key}");
            var ctx = new RuleEvaluationContext(Fields("request"), Fields("state"));
            var a = Fails(oldRules[action], ctx);
            var b = Fails(proposed[action], ctx);
            if (a is null || b is null) { count.Unresolved++; continue; }
            count.Compared++;
            if (a.Value) count.Baseline++;
            if (b.Value) count.Candidate++;
            if (!a.Value && b.Value) count.Added++;
            if (a.Value && !b.Value) count.Removed++;
        }
        static string Hash(RulePackDocument pack) =>
            Convert.ToHexStringLower(SHA256.HashData(RulePackCanonicalCodec.Serialize(pack)));
        await output.WriteLineAsync(JsonSerializer.Serialize(new
        {
            schema = "certael.trial.v1", tenant = before.TenantId, environment = before.EnvironmentId,
            game = before.GameId, pack = before.PackId, baseline = Hash(before), candidate = Hash(after), groups
        }, JsonSerializerOptions.Web));
        return groups.Values.Any(x => x.Unresolved != 0) ? 1 : 0;
    }

    private sealed class Counts
    {
        public int Compared { get; set; }
        public int Baseline { get; set; }
        public int Candidate { get; set; }
        public int Added { get; set; }
        public int Removed { get; set; }
        public int Unresolved { get; set; }
    }
}
