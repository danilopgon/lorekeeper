using Api.SharedKernel;

namespace Api.Common.Ai;

/// <summary>Turns texts into vectors with the configured embedding model (`05`, ADR-013).</summary>
public interface IEmbeddingGenerator
{
    /// <summary>One vector per text, in input order; a provider failure is an <see cref="AiErrors"/> error.</summary>
    Task<Result<Embeddings>> GenerateAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken);
}

/// <summary>Vectors with the model and dimension that produced them, so vectors of different models never mix.</summary>
public sealed record Embeddings(string Model, int Dimensions, IReadOnlyList<ReadOnlyMemory<float>> Vectors);
