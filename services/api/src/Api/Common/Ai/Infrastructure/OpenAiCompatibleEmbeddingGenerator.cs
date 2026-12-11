using Api.SharedKernel;
using Microsoft.Extensions.AI;
using ProviderEmbeddingGenerator = Microsoft.Extensions.AI.IEmbeddingGenerator<string, Microsoft.Extensions.AI.Embedding<float>>;

namespace Api.Common.Ai.Infrastructure;

/// <summary>Embeddings through an OpenAI-compatible <c>/v1/embeddings</c> endpoint, validated before they leave the adapter.</summary>
internal sealed class OpenAiCompatibleEmbeddingGenerator(ProviderEmbeddingGenerator provider, AiOptions options)
    : IEmbeddingGenerator
{
    public async Task<Result<Embeddings>> GenerateAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        if (texts.Count == 0)
        {
            return new Embeddings(options.EmbeddingModel, options.EmbeddingDimensions, []);
        }

        GeneratedEmbeddings<Embedding<float>> generated;
        try
        {
            generated = await provider.GenerateAsync(texts, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (ProviderFailures.Classify(exception, cancellationToken) is { } error)
        {
            return error;
        }

        if (generated.Count != texts.Count || !generated.All(IsValidVector))
        {
            return AiErrors.InvalidResponse;
        }

        return new Embeddings(options.EmbeddingModel, options.EmbeddingDimensions, [.. generated.Select(embedding => embedding.Vector)]);
    }

    private bool IsValidVector(Embedding<float> embedding) =>
        embedding.Vector.Length == options.EmbeddingDimensions && AllFinite(embedding.Vector.Span);

    private static bool AllFinite(ReadOnlySpan<float> values)
    {
        foreach (var value in values)
        {
            if (!float.IsFinite(value))
            {
                return false;
            }
        }

        return true;
    }
}
