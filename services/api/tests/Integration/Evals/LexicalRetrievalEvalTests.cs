using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Integration.Modules.Sources;
using Xunit.Abstractions;

namespace Integration.Evals;

/// <summary>
/// The lexical retrieval eval (`05`, `08`): imports the synthetic corpus in `tests/evals/fixtures`, asks every case
/// through the search endpoint and scores Recall@K and MRR per source. It fails when either falls below the committed
/// baseline or when a result belongs to another campaign. Set <c>LOREKEEPER_EVAL_RECORD=1</c> to rewrite the baseline.
/// </summary>
public sealed class LexicalRetrievalEvalTests(ITestOutputHelper output) : IAsyncLifetime
{
    private SourcesApi _api = null!;

    public async Task InitializeAsync() => _api = await SourcesApi.StartAsync();

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task Lexical_retrieval_meets_the_recorded_baseline_without_campaign_leakage()
    {
        var corpus = await RetrievalEval.ImportCorpusAsync(_api, _api.WaitUntilAvailableAsync);

        var scores = new List<CaseScore>();
        foreach (var evalCase in RetrievalEval.LoadCases())
        {
            var campaign = corpus[evalCase.Campaign];
            scores.Add(RetrievalEval.Score(evalCase, campaign, await SearchAsync(campaign.Id, evalCase.SearchText)));
        }

        await RetrievalEval.CheckOrRecordBaselineAsync("lexical.json", scores, output);
    }

    private async Task<List<string>> SearchAsync(string campaignId, string question)
    {
        var body = await _api.Client.GetFromJsonAsync<JsonObject>(
            $"/api/campaigns/{campaignId}/sources/search?q={Uri.EscapeDataString(question)}&limit={RetrievalEval.K}");
        return body!["results"]!.AsArray().Select(result => result!["sourceId"]!.GetValue<string>()).ToList();
    }
}
