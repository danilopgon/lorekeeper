using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Api.Common.Ai;
using Api.SharedKernel;

namespace Integration.Evals;

/// <summary>
/// Recorded <c>bge-m3</c> vectors keyed by the SHA-256 of each text, so the vector eval runs in CI without a model
/// (`05`, Vector retrieval). Each vector is stored as little-endian float32 in base64.
/// </summary>
internal sealed record FrozenEmbeddingFile(string Model, int Dimensions, SortedDictionary<string, string> Vectors)
{
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static string Path => System.IO.Path.Combine(RetrievalEval.EvalsDirectory(), "fixtures", "embeddings", "bge-m3.json");

    public static string Key(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public static string Encode(ReadOnlyMemory<float> vector) => Convert.ToBase64String(MemoryMarshal.AsBytes(vector.Span));

    public static float[] Decode(string base64) => MemoryMarshal.Cast<byte, float>(Convert.FromBase64String(base64)).ToArray();
}

/// <summary>Answers from the frozen vectors; a text without one fails the job and is listed in <see cref="Missing"/>.</summary>
internal sealed class FrozenEmbeddingGenerator(FrozenEmbeddingFile file) : IEmbeddingGenerator
{
    public ConcurrentBag<string> Missing { get; } = [];

    public static FrozenEmbeddingGenerator Load() =>
        new(JsonSerializer.Deserialize<FrozenEmbeddingFile>(File.ReadAllText(FrozenEmbeddingFile.Path), FrozenEmbeddingFile.Json)!);

    public Task<Result<Embeddings>> GenerateAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        var vectors = new List<ReadOnlyMemory<float>>(texts.Count);
        foreach (var text in texts)
        {
            if (!file.Vectors.TryGetValue(FrozenEmbeddingFile.Key(text), out var encoded))
            {
                Missing.Add(text);
                return Task.FromResult<Result<Embeddings>>(AiErrors.InvalidResponse);
            }

            vectors.Add(FrozenEmbeddingFile.Decode(encoded));
        }

        return Task.FromResult<Result<Embeddings>>(new Embeddings(file.Model, file.Dimensions, vectors));
    }
}

/// <summary>Passes calls to a real provider and keeps every vector it returns, to write a new frozen file.</summary>
internal sealed class RecordingEmbeddingGenerator(IEmbeddingGenerator provider) : IEmbeddingGenerator
{
    private readonly ConcurrentDictionary<string, string> _vectors = new();
    private string? _model;
    private int _dimensions;

    public async Task<Result<Embeddings>> GenerateAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        var result = await provider.GenerateAsync(texts, cancellationToken);
        if (result.IsSuccess)
        {
            _model = result.Value.Model;
            _dimensions = result.Value.Dimensions;
            foreach (var (text, vector) in texts.Zip(result.Value.Vectors))
            {
                _vectors[FrozenEmbeddingFile.Key(text)] = FrozenEmbeddingFile.Encode(vector);
            }
        }

        return result;
    }

    /// <summary>Writes the recorded vectors merged into the existing file, so recording one eval keeps the others' vectors.</summary>
    public async Task WriteAsync()
    {
        var vectors = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (File.Exists(FrozenEmbeddingFile.Path))
        {
            var existing = JsonSerializer.Deserialize<FrozenEmbeddingFile>(await File.ReadAllTextAsync(FrozenEmbeddingFile.Path), FrozenEmbeddingFile.Json)!;
            if (existing.Model == _model && existing.Dimensions == _dimensions)
            {
                foreach (var (key, vector) in existing.Vectors)
                {
                    vectors[key] = vector;
                }
            }
        }

        foreach (var (key, vector) in _vectors)
        {
            vectors[key] = vector;
        }

        var file = new FrozenEmbeddingFile(_model!, _dimensions, vectors);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FrozenEmbeddingFile.Path)!);
        await File.WriteAllTextAsync(FrozenEmbeddingFile.Path, JsonSerializer.Serialize(file, FrozenEmbeddingFile.Json) + "\n");
    }
}
