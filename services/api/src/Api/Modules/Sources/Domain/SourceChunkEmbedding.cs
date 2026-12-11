namespace Api.Modules.Sources.Domain;

/// <summary>The embedding of one chunk, tagged with the model that produced it (`03`, `05` Vector retrieval).</summary>
public sealed class SourceChunkEmbedding
{
    private SourceChunkEmbedding()
    {
        Model = null!;
    }

    private SourceChunkEmbedding(SourceChunk chunk, string model, ReadOnlyMemory<float> vector)
    {
        ChunkId = chunk.Id;
        CampaignId = chunk.CampaignId;
        Model = model;
        Dimensions = vector.Length;
        Vector = vector.ToArray();
    }

    public Guid ChunkId { get; private set; }
    public Guid CampaignId { get; private set; }
    public string Model { get; private set; }
    public int Dimensions { get; private set; }
    public float[] Vector { get; private set; } = [];

    public static SourceChunkEmbedding Create(SourceChunk chunk, string model, ReadOnlyMemory<float> vector) => new(chunk, model, vector);
}
