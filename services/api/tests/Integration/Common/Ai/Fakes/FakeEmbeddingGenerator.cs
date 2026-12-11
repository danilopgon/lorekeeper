using System.Security.Cryptography;
using System.Text;
using Api.Common.Ai;
using Api.SharedKernel;

namespace Integration.Common.Ai.Fakes;

/// <summary>
/// Deterministic, unit-length vectors derived from a hash of each text: the same text always gets the same vector,
/// different texts get unrelated ones. It verifies orchestration, not semantic similarity.
/// </summary>
public sealed class FakeEmbeddingGenerator(int dimensions = FakeEmbeddingGenerator.DefaultDimensions) : IEmbeddingGenerator
{
    public const int DefaultDimensions = 1024;

    public const string ModelName = "fake-embedding";

    public Task<Result<Embeddings>> GenerateAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Result<Embeddings> result = new Embeddings(ModelName, dimensions, [.. texts.Select(Embed)]);
        return Task.FromResult(result);
    }

    private ReadOnlyMemory<float> Embed(string text)
    {
        var seed = BitConverter.ToInt32(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        var random = new Random(seed);
        var vector = new float[dimensions];
        for (var index = 0; index < vector.Length; index++)
        {
            vector[index] = (float)(random.NextDouble() * 2 - 1);
        }

        var length = MathF.Sqrt(vector.Sum(value => value * value));
        for (var index = 0; index < vector.Length; index++)
        {
            vector[index] /= length;
        }

        return vector;
    }
}
