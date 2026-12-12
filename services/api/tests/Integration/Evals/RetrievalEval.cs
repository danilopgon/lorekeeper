using System.Globalization;
using System.Text.Json;
using FluentAssertions;
using Integration.Modules.Sources;
using Xunit.Abstractions;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Integration.Evals;

/// <summary>
/// What the lexical and vector retrieval evals share (`05`, `08`): the synthetic corpus in <c>tests/evals/fixtures</c>,
/// its cases, Recall@K and MRR by source, the campaign-leakage check and the committed baselines.
/// </summary>
internal static class RetrievalEval
{
    public const int K = 10;
    public const string RecordVariable = "LOREKEEPER_EVAL_RECORD";

    private static readonly JsonSerializerOptions BaselineJson = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static bool Recording => Environment.GetEnvironmentVariable(RecordVariable) == "1";

    public static string EvalsDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "tests", "evals");
            if (File.Exists(Path.Combine(candidate, "fixtures", "cases.yaml")))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("tests/evals/fixtures/cases.yaml was not found above the test output directory.");
    }

    public static List<EvalCase> LoadCases() =>
        new DeserializerBuilder()
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .IgnoreUnmatchedProperties()
            .Build()
            .Deserialize<List<EvalCase>>(File.ReadAllText(Path.Combine(EvalsDirectory(), "fixtures", "cases.yaml")));

    /// <summary>Imports each campaign folder as one campaign, waiting for each source with <paramref name="waitUntilReady"/>.</summary>
    public static async Task<Dictionary<string, CorpusCampaign>> ImportCorpusAsync(SourcesApi api, Func<string, string, Task> waitUntilReady)
    {
        var campaigns = new Dictionary<string, CorpusCampaign>();
        foreach (var folder in Directory.GetDirectories(Path.Combine(EvalsDirectory(), "fixtures", "corpus")).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(folder);
            var campaignId = await api.CreateCampaignAsync(name);
            var files = new Dictionary<string, string>();

            // One file at a time, in name order, so creation times and therefore rank ties are reproducible.
            foreach (var file in Directory.GetFiles(folder).Order(StringComparer.Ordinal))
            {
                var fileName = Path.GetFileName(file);
                var sourceId = await api.ImportAsync(campaignId, fileName, await File.ReadAllTextAsync(file), fileName);
                await waitUntilReady(campaignId, sourceId);
                files[sourceId] = fileName;
            }

            campaigns[name] = new CorpusCampaign(campaignId, files);
        }

        return campaigns;
    }

    /// <summary>Scores one case by source and fails when a result belongs to another campaign.</summary>
    public static CaseScore Score(EvalCase evalCase, CorpusCampaign campaign, IReadOnlyList<string> resultSourceIds)
    {
        var leaked = resultSourceIds.Where(id => !campaign.FilesBySourceId.ContainsKey(id)).ToList();
        leaked.Should().BeEmpty($"{evalCase.Id} must only retrieve sources of {evalCase.Campaign}");

        var ranked = resultSourceIds.Select(id => campaign.FilesBySourceId[id]).Distinct().ToList();
        var found = evalCase.ExpectedSources.Count(ranked.Contains);
        var firstRank = ranked.FindIndex(evalCase.ExpectedSources.Contains);
        return new CaseScore(
            evalCase.Id,
            Round((double)found / evalCase.ExpectedSources.Count),
            firstRank < 0 ? 0 : Round(1.0 / (firstRank + 1)),
            ranked);
    }

    /// <summary>Writes the baseline when recording; otherwise fails when Recall@K or MRR falls below it.</summary>
    public static async Task CheckOrRecordBaselineAsync(string baselineFileName, IReadOnlyList<CaseScore> scores, ITestOutputHelper output)
    {
        var run = new Baseline(K, Round(scores.Average(score => score.RecallAtK)), Round(scores.Average(score => score.ReciprocalRank)), scores);
        foreach (var score in scores)
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{score.Id}: recall@{K}={score.RecallAtK:0.###} rr={score.ReciprocalRank:0.###} [{string.Join(", ", score.Ranked)}]"));
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Recall@{K}={run.RecallAtK:0.###} MRR={run.Mrr:0.###}"));

        var baselinePath = Path.Combine(EvalsDirectory(), "baselines", baselineFileName);
        if (Recording)
        {
            Environment.GetEnvironmentVariable("CI").Should().NotBe("true", "the baseline is recorded locally, never by CI, so the gate cannot switch off silently");
            await File.WriteAllTextAsync(baselinePath, JsonSerializer.Serialize(run, BaselineJson) + "\n");
            return;
        }

        var baseline = JsonSerializer.Deserialize<Baseline>(await File.ReadAllTextAsync(baselinePath), BaselineJson)!;
        run.RecallAtK.Should().BeGreaterThanOrEqualTo(baseline.RecallAtK, $"Recall@{K} must not fall below the baseline in {baselinePath}");
        run.Mrr.Should().BeGreaterThanOrEqualTo(baseline.Mrr, $"MRR must not fall below the baseline in {baselinePath}");
    }

    private static double Round(double value) => Math.Round(value, 4);
}

internal sealed record CorpusCampaign(string Id, Dictionary<string, string> FilesBySourceId);

internal sealed record CaseScore(string Id, double RecallAtK, double ReciprocalRank, IReadOnlyList<string> Ranked);

internal sealed record Baseline(int K, double RecallAtK, double Mrr, IReadOnlyList<CaseScore> Cases);

internal sealed class EvalCase
{
    public string Id { get; set; } = "";
    public string Campaign { get; set; } = "";
    public string Question { get; set; } = "";
    public string? PreviousQuestion { get; set; }

    /// <summary>What Chat searches with: a follow-up adds the previous question before the current one (`05`, Fusion).</summary>
    public string SearchText => PreviousQuestion is null ? Question : $"{PreviousQuestion} {Question}";
    public List<string> ExpectedSources { get; set; } = [];
}
