using System.Text.Json.Nodes;
using Api.Common.Ai;
using Api.Common.Ai.Infrastructure;
using Api.Modules.Sources.Application.SearchSources;
using FluentAssertions;
using Integration.Common.Ai;
using Integration.Modules.Sources;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit.Abstractions;

namespace Integration.Evals;

/// <summary>
/// The vector retrieval eval (`05`, Vector retrieval): the same corpus, cases and K as the lexical eval, scored by
/// semantic search over frozen <c>bge-m3</c> vectors, so CI runs it without a model. It fails below the committed
/// baseline, on campaign leakage, or when a text has no frozen vector. To record new vectors and the baseline, run it
/// with <c>LOREKEEPER_EVAL_RECORD=1</c> and <c>LOREKEEPER_OLLAMA_ENDPOINT</c> pointing at an Ollama with <c>bge-m3</c>.
/// </summary>
public sealed class VectorRetrievalEvalTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string RecordCommand =
        "LOREKEEPER_EVAL_RECORD=1 LOREKEEPER_OLLAMA_ENDPOINT=http://localhost:11434/v1 dotnet test services/api/tests/Integration --filter VectorRetrievalEvalTests";

    private readonly FrozenEmbeddingGenerator? _frozen = RetrievalEval.Recording ? null : FrozenEmbeddingGenerator.Load();
    private readonly RecordingEmbeddingGenerator? _recording = RetrievalEval.Recording ? Recorder() : null;
    private SourcesApi _api = null!;

    public async Task InitializeAsync() =>
        _api = await SourcesApi.StartAsync(configureServices: services =>
            services.Replace(ServiceDescriptor.Singleton<IEmbeddingGenerator>((IEmbeddingGenerator?)_frozen ?? _recording!)));

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task Vector_retrieval_meets_the_recorded_baseline_without_campaign_leakage()
    {
        var corpus = await RetrievalEval.ImportCorpusAsync(_api, WaitUntilEmbeddedAsync);

        var scores = new List<CaseScore>();
        foreach (var evalCase in RetrievalEval.LoadCases())
        {
            var campaign = corpus[evalCase.Campaign];
            scores.Add(RetrievalEval.Score(evalCase, campaign, await SearchAsync(campaign.Id, evalCase.SearchText)));
        }

        _frozen?.Missing.Should().BeEmpty($"every chunk and question needs a frozen vector; re-record them with: {RecordCommand}");
        if (_recording is not null)
        {
            await _recording.WriteAsync();
        }

        await RetrievalEval.CheckOrRecordBaselineAsync("vector.json", scores, output);
    }

    private async Task WaitUntilEmbeddedAsync(string campaignId, string sourceId)
    {
        // A real provider gets up to 30 s per attempt and several attempts; frozen vectors answer at once.
        var budget = _frozen is null ? TimeSpan.FromMinutes(5) : TimeSpan.FromSeconds(15);
        var source = await _api.WaitForSourceAsync(campaignId, sourceId, source =>
            source["semanticIndex"]?["state"]?.GetValue<string>() is "ready" or "failed", budget);
        _frozen?.Missing.Should().BeEmpty($"every chunk needs a frozen vector; re-record them with: {RecordCommand}");
        source["semanticIndex"]!["state"]!.GetValue<string>().Should().Be("ready", ((JsonNode)source).ToJsonString());
    }

    private async Task<List<string>> SearchAsync(string campaignId, string question)
    {
        await using var scope = _api.Services.CreateAsyncScope();
        var results = await scope.ServiceProvider.GetRequiredService<ISender>()
            .Send(new SearchSourcesSemanticallyQuery(Guid.Parse(campaignId), question, RetrievalEval.K));
        results.IsSuccess.Should().BeTrue($"the question needs a frozen vector; re-record them with: {RecordCommand}");
        return results.Value.Select(result => result.SourceId).ToList();
    }

    private static RecordingEmbeddingGenerator Recorder()
    {
        Environment.GetEnvironmentVariable(OllamaFactAttribute.EndpointVariable).Should()
            .NotBeNullOrWhiteSpace($"recording frozen vectors needs {OllamaFactAttribute.EndpointVariable} pointing at an Ollama with bge-m3");
        return new RecordingEmbeddingGenerator(OpenAiCompatibleProvider.CreateEmbeddingGenerator(OllamaFactAttribute.Options()));
    }
}
