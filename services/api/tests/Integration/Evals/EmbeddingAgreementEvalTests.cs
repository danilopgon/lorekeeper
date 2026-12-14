using System.Globalization;
using System.Text.Json;
using Api.Common.Ai;
using Api.Common.Ai.Infrastructure;
using Api.Modules.Sources.Domain;
using Api.Modules.Sources.Domain.Chunking;
using FluentAssertions;
using Integration.Common.Ai;
using Microsoft.Extensions.Configuration;
using Xunit.Abstractions;

namespace Integration.Evals;

/// <summary>
/// Checks that Ollama and Workers AI produce the same <c>bge-m3</c> vectors for the eval corpus (ADR-013, `05` Vector
/// retrieval): every chunk and question is embedded by both and compared by cosine similarity. It needs a local Ollama
/// and the Workers AI user secrets (`09`), so CI skips it. The result is written to
/// <c>tests/evals/runs/05b-embedding-agreement.json</c>.
/// </summary>
public sealed class EmbeddingAgreementEvalTests(ITestOutputHelper output)
{
    /// <summary>The lowest cosine similarity accepted between the two providers' vectors for the same text.</summary>
    public const double Tolerance = 0.999;

    private const int BatchSize = 32;

    [WorkersAiFact]
    public async Task Ollama_and_Workers_AI_embed_the_corpus_alike()
    {
        var texts = CorpusTexts();
        var ollama = await EmbedAllAsync(OpenAiCompatibleProvider.CreateEmbeddingGenerator(OllamaFactAttribute.Options()), texts);
        var workers = await EmbedAllAsync(OpenAiCompatibleProvider.CreateEmbeddingGenerator(WorkersAiFactAttribute.Options()), texts);

        var similarities = texts.Select((_, index) => Cosine(ollama[index].Span, workers[index].Span)).ToList();
        var run = new AgreementRun(
            DateTimeOffset.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            OllamaFactAttribute.Options().EmbeddingModel,
            WorkersAiFactAttribute.Options().EmbeddingModel,
            texts.Count,
            Math.Round(similarities.Min(), 6),
            Math.Round(similarities.Average(), 6),
            Tolerance);
        output.WriteLine(JsonSerializer.Serialize(run));

        var path = Path.Combine(RetrievalEval.EvalsDirectory(), "runs", "05b-embedding-agreement.json");
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(run, FrozenEmbeddingFile.Json) + "\n");

        run.MinimumCosine.Should().BeGreaterThanOrEqualTo(Tolerance, "both providers serve the same bge-m3 model");
    }

    /// <summary>Every chunk of the corpus, cut as the ingestion job cuts it, and every eval question.</summary>
    private static List<string> CorpusTexts()
    {
        var corpus = Path.Combine(RetrievalEval.EvalsDirectory(), "fixtures", "corpus");
        var chunks = Directory.GetFiles(corpus, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .SelectMany(file =>
            {
                var text = SourceText.Create(File.ReadAllText(file)).Value!.Value;
                return Path.GetExtension(file) is ".md" or ".markdown" ? MarkdownChunker.Chunk(text) : PlainTextChunker.Chunk(text);
            })
            .Select(draft => draft.Text);
        return [.. chunks.Concat(RetrievalEval.LoadCases().Select(evalCase => evalCase.Question)).Distinct()];
    }

    private static async Task<List<ReadOnlyMemory<float>>> EmbedAllAsync(IEmbeddingGenerator generator, IReadOnlyList<string> texts)
    {
        var vectors = new List<ReadOnlyMemory<float>>(texts.Count);
        foreach (var batch in texts.Chunk(BatchSize))
        {
            var result = await generator.GenerateAsync(batch, CancellationToken.None);
            result.IsSuccess.Should().BeTrue(result.Error?.Code);
            vectors.AddRange(result.Value.Vectors);
        }

        return vectors;
    }

    private static double Cosine(ReadOnlySpan<float> left, ReadOnlySpan<float> right)
    {
        double dot = 0, leftNorm = 0, rightNorm = 0;
        for (var index = 0; index < left.Length; index++)
        {
            dot += left[index] * right[index];
            leftNorm += left[index] * left[index];
            rightNorm += right[index] * right[index];
        }

        return dot / (Math.Sqrt(leftNorm) * Math.Sqrt(rightNorm));
    }

    private sealed record AgreementRun(
        string Date, string OllamaModel, string WorkersAiModel, int Texts, double MinimumCosine, double MeanCosine, double Tolerance);
}

/// <summary>
/// Runs only with a local Ollama (<see cref="OllamaFactAttribute.EndpointVariable"/>) and the Workers AI user secrets
/// (id <c>lorekeeper</c>, keys <c>WorkersAi:ApiToken</c> and <c>WorkersAi:AccountId</c>; `09`).
/// </summary>
public sealed class WorkersAiFactAttribute : FactAttribute
{
    public const string UserSecretsId = "lorekeeper";
    public const string WorkersAiModel = "@cf/baai/bge-m3";

    public WorkersAiFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(OllamaFactAttribute.EndpointVariable)))
        {
            Skip = $"Set {OllamaFactAttribute.EndpointVariable} to run against a local Ollama.";
        }
        else if (!HasSecrets())
        {
            Skip = $"Store WorkersAi:ApiToken and WorkersAi:AccountId as user secrets with id {UserSecretsId} (docs/09-delivery.md).";
        }
    }

    /// <summary>The API's AI settings pointed at Workers AI's OpenAI-compatible endpoint, as production configures them (`09`).</summary>
    public static AiOptions Options()
    {
        var options = OllamaFactAttribute.Options();
        options.Endpoint = new Uri($"https://api.cloudflare.com/client/v4/accounts/{Secrets()["WorkersAi:AccountId"]}/ai/v1");
        options.ApiKey = Secrets()["WorkersAi:ApiToken"];
        options.EmbeddingModel = WorkersAiModel;
        return options;
    }

    /// <summary>True when both Workers AI user secrets are set; their values are never read out.</summary>
    public static bool HasSecrets() =>
        !string.IsNullOrWhiteSpace(Secrets()["WorkersAi:ApiToken"]) && !string.IsNullOrWhiteSpace(Secrets()["WorkersAi:AccountId"]);

    private static IConfiguration Secrets() => new ConfigurationBuilder().AddUserSecrets(UserSecretsId).Build();
}
