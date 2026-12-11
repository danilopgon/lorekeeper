using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Integration.Modules.Sources;
using Xunit.Abstractions;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Integration.Evals;

/// <summary>
/// The lexical retrieval eval (`05`, `08`): imports the synthetic corpus in `tests/evals/fixtures`, asks every case
/// through the search endpoint and scores Recall@K and MRR per source. It fails when either falls below the committed
/// baseline or when a result belongs to another campaign. Set <c>LOREKEEPER_EVAL_RECORD=1</c> to rewrite the baseline.
/// </summary>
public sealed class LexicalRetrievalEvalTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const int K = 10;
    private const string RecordVariable = "LOREKEEPER_EVAL_RECORD";
    private static readonly JsonSerializerOptions BaselineJson = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private SourcesApi _api = null!;

    public async Task InitializeAsync() => _api = await SourcesApi.StartAsync();

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task Lexical_retrieval_meets_the_recorded_baseline_without_campaign_leakage()
    {
        var evals = EvalsDirectory();
        var corpus = await ImportCorpusAsync(Path.Combine(evals, "fixtures", "corpus"));
        var cases = LoadCases(Path.Combine(evals, "fixtures", "cases.yaml"));

        var scores = new List<CaseScore>();
        foreach (var evalCase in cases)
        {
            var campaign = corpus[evalCase.Campaign];
            var results = await SearchAsync(campaign.Id, evalCase.Question);

            var leaked = results.Where(id => !campaign.FilesBySourceId.ContainsKey(id)).ToList();
            leaked.Should().BeEmpty($"{evalCase.Id} must only retrieve sources of {evalCase.Campaign}");

            var ranked = results.Select(id => campaign.FilesBySourceId[id]).Distinct().ToList();
            var found = evalCase.ExpectedSources.Count(ranked.Contains);
            var firstRank = ranked.FindIndex(evalCase.ExpectedSources.Contains);
            scores.Add(new CaseScore(
                evalCase.Id,
                Round((double)found / evalCase.ExpectedSources.Count),
                firstRank < 0 ? 0 : Round(1.0 / (firstRank + 1)),
                ranked));
        }

        var run = new Baseline(K, Round(scores.Average(score => score.RecallAtK)), Round(scores.Average(score => score.ReciprocalRank)), scores);
        foreach (var score in scores)
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{score.Id}: recall@{K}={score.RecallAtK:0.###} rr={score.ReciprocalRank:0.###} [{string.Join(", ", score.Ranked)}]"));
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Recall@{K}={run.RecallAtK:0.###} MRR={run.Mrr:0.###}"));

        var baselinePath = Path.Combine(evals, "baselines", "lexical.json");
        if (Environment.GetEnvironmentVariable(RecordVariable) == "1")
        {
            Environment.GetEnvironmentVariable("CI").Should().NotBe("true", "the baseline is recorded locally, never by CI, so the gate cannot switch off silently");
            await File.WriteAllTextAsync(baselinePath, JsonSerializer.Serialize(run, BaselineJson) + "\n");
            return;
        }

        var baseline = JsonSerializer.Deserialize<Baseline>(await File.ReadAllTextAsync(baselinePath), BaselineJson)!;
        run.RecallAtK.Should().BeGreaterThanOrEqualTo(baseline.RecallAtK, $"Recall@{K} must not fall below the baseline in {baselinePath}");
        run.Mrr.Should().BeGreaterThanOrEqualTo(baseline.Mrr, $"MRR must not fall below the baseline in {baselinePath}");
    }

    private async Task<Dictionary<string, CorpusCampaign>> ImportCorpusAsync(string corpusDirectory)
    {
        var campaigns = new Dictionary<string, CorpusCampaign>();
        foreach (var folder in Directory.GetDirectories(corpusDirectory).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(folder);
            var campaignId = await _api.CreateCampaignAsync(name);
            var files = new Dictionary<string, string>();

            // One file at a time, in name order, so creation times and therefore rank ties are reproducible.
            foreach (var file in Directory.GetFiles(folder).Order(StringComparer.Ordinal))
            {
                var fileName = Path.GetFileName(file);
                var sourceId = await _api.ImportAsync(campaignId, fileName, await File.ReadAllTextAsync(file), fileName);
                await _api.WaitUntilAvailableAsync(campaignId, sourceId);
                files[sourceId] = fileName;
            }

            campaigns[name] = new CorpusCampaign(campaignId, files);
        }

        return campaigns;
    }

    private async Task<List<string>> SearchAsync(string campaignId, string question)
    {
        var body = await _api.Client.GetFromJsonAsync<JsonObject>(
            $"/api/campaigns/{campaignId}/sources/search?q={Uri.EscapeDataString(question)}&limit={K}");
        return body!["results"]!.AsArray().Select(result => result!["sourceId"]!.GetValue<string>()).ToList();
    }

    private static List<EvalCase> LoadCases(string path) =>
        new DeserializerBuilder()
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .IgnoreUnmatchedProperties()
            .Build()
            .Deserialize<List<EvalCase>>(File.ReadAllText(path));

    private static string EvalsDirectory()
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

    private static double Round(double value) => Math.Round(value, 4);

    private sealed record CorpusCampaign(string Id, Dictionary<string, string> FilesBySourceId);

    private sealed record CaseScore(string Id, double RecallAtK, double ReciprocalRank, IReadOnlyList<string> Ranked);

    private sealed record Baseline(int K, double RecallAtK, double Mrr, IReadOnlyList<CaseScore> Cases);

    private sealed class EvalCase
    {
        public string Id { get; set; } = "";
        public string Campaign { get; set; } = "";
        public string Question { get; set; } = "";
        public List<string> ExpectedSources { get; set; } = [];
    }
}
