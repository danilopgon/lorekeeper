using System.Text.Json.Nodes;
using Api.Common.Ai;
using Api.Common.Ai.Infrastructure;
using Api.Modules.Chat.Application.Answering;
using Api.Modules.Sources.Application.RetrieveEvidence;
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
/// The fused retrieval eval (`05`, Fusion): the same corpus, cases and K as the lexical and vector evals, scored over
/// Chat's evidence, and context recall: whether the expected sources still reach the prompt once the 4,096-token budget
/// packs the evidence. It runs on the frozen <c>bge-m3</c> vectors and fails below either committed baseline. To record,
/// run it with <c>LOREKEEPER_EVAL_RECORD=1</c> and <c>LOREKEEPER_OLLAMA_ENDPOINT</c> pointing at an Ollama with <c>bge-m3</c>.
/// </summary>
public sealed class FusedRetrievalEvalTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string RecordCommand =
        "LOREKEEPER_EVAL_RECORD=1 LOREKEEPER_OLLAMA_ENDPOINT=http://localhost:11434/v1 dotnet test services/api/tests/Integration --filter FusedRetrievalEvalTests";

    private readonly FrozenEmbeddingGenerator? _frozen = RetrievalEval.Recording ? null : FrozenEmbeddingGenerator.Load();
    private readonly RecordingEmbeddingGenerator? _recording = RetrievalEval.Recording ? Recorder() : null;
    private SourcesApi _api = null!;

    public async Task InitializeAsync() =>
        _api = await SourcesApi.StartAsync(configureServices: services =>
            services.Replace(ServiceDescriptor.Singleton<IEmbeddingGenerator>((IEmbeddingGenerator?)_frozen ?? _recording!)));

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task Fused_retrieval_and_context_recall_meet_the_recorded_baselines_without_campaign_leakage()
    {
        var corpus = await RetrievalEval.ImportCorpusAsync(_api, WaitUntilEmbeddedAsync);

        var fused = new List<CaseScore>();
        var packed = new List<CaseScore>();
        foreach (var evalCase in RetrievalEval.LoadCases())
        {
            var campaign = corpus[evalCase.Campaign];
            var evidence = await RetrieveAsync(campaign.Id, evalCase.SearchText);
            fused.Add(RetrievalEval.Score(evalCase, campaign, [.. evidence.Take(RetrievalEval.K).Select(SourceId)]));
            if (evalCase.PreviousQuestion is not null)
            {
                // Recorded for `05`: the same follow-up searched with the current question alone.
                var alone = RetrievalEval.Score(evalCase, campaign, [.. (await RetrieveAsync(campaign.Id, evalCase.Question)).Take(RetrievalEval.K).Select(SourceId)]);
                output.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{evalCase.Id} with the current question alone: recall@{RetrievalEval.K}={alone.RecallAtK} rr={alone.ReciprocalRank} [{string.Join(", ", alone.Ranked)}]"));
            }

            var context = AnswerContextBuilder.Build(evalCase.Question, [], evidence, new AnswerContextOptions());
            packed.Add(RetrievalEval.Score(evalCase, campaign, [.. context.Fragments.Select(fragment => SourceId(fragment.Chunk))]));
        }

        _frozen?.Missing.Should().BeEmpty($"every chunk and question needs a frozen vector; re-record them with: {RecordCommand}");
        if (_recording is not null)
        {
            await _recording.WriteAsync();
        }

        await RetrievalEval.CheckOrRecordBaselineAsync("fused.json", fused, output);
        output.WriteLine("Context (4,096 tokens):");
        await RetrievalEval.CheckOrRecordBaselineAsync("context.json", packed, output);
    }

    private static string SourceId(RetrievedChunk chunk) => Api.SharedKernel.CanonicalUuid.Format(chunk.SourceId);

    private async Task WaitUntilEmbeddedAsync(string campaignId, string sourceId)
    {
        var budget = _frozen is null ? TimeSpan.FromMinutes(5) : TimeSpan.FromSeconds(15);
        var source = await _api.WaitForSourceAsync(campaignId, sourceId, source =>
            source["semanticIndex"]?["state"]?.GetValue<string>() is "ready" or "failed", budget);
        _frozen?.Missing.Should().BeEmpty($"every chunk needs a frozen vector; re-record them with: {RecordCommand}");
        source["semanticIndex"]!["state"]!.GetValue<string>().Should().Be("ready", ((JsonNode)source).ToJsonString());
    }

    private async Task<IReadOnlyList<RetrievedChunk>> RetrieveAsync(string campaignId, string question)
    {
        await using var scope = _api.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<ISender>()
            .Send(new RetrieveEvidenceQuery(Guid.Parse(campaignId), question));
        result.IsSuccess.Should().BeTrue($"the question needs a frozen vector; re-record them with: {RecordCommand}");
        return result.Value;
    }

    private static RecordingEmbeddingGenerator Recorder()
    {
        Environment.GetEnvironmentVariable(OllamaFactAttribute.EndpointVariable).Should()
            .NotBeNullOrWhiteSpace($"recording frozen vectors needs {OllamaFactAttribute.EndpointVariable} pointing at an Ollama with bge-m3");
        return new RecordingEmbeddingGenerator(OpenAiCompatibleProvider.CreateEmbeddingGenerator(OllamaFactAttribute.Options()));
    }
}
