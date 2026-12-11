namespace Api.Modules.Sources.Domain;

public enum IngestionJobState
{
    Queued,
    Processing,
    Succeeded,
    Failed
}

/// <summary>What a job does with its version: publish it, or embed the chunks of the published version (`03`).</summary>
public enum IngestionJobKind
{
    Process,
    Embed
}

public sealed class SourceIngestionJob
{
    public const string UnavailableCode = "source_processing_unavailable";
    public const string FailedCode = "source_processing_failed";
    public const string EmbeddingUnavailableCode = "source_embedding_unavailable";
    public const string EmbeddingFailedCode = "source_embedding_failed";

    private SourceIngestionJob()
    {
    }

    private SourceIngestionJob(Guid id, SourceVersion version, IngestionJobKind kind, DateTimeOffset now)
    {
        Id = id;
        CampaignId = version.CampaignId;
        SourceVersionId = version.Id;
        Kind = kind;
        State = IngestionJobState.Queued;
        NextAttemptAt = now;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid Id { get; private set; }
    public Guid CampaignId { get; private set; }
    public Guid SourceVersionId { get; private set; }
    public IngestionJobKind Kind { get; private set; }
    public IngestionJobState State { get; private set; }
    public int Attempts { get; private set; }
    public DateTimeOffset NextAttemptAt { get; private set; }
    public DateTimeOffset? LeaseExpiresAt { get; private set; }
    public string? ErrorCode { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static SourceIngestionJob Create(SourceVersion version, DateTimeOffset now) =>
        new(Guid.NewGuid(), version, IngestionJobKind.Process, now.ToUniversalTime());

    /// <summary>The job that embeds a version's chunks once it is published (`05`, Vector retrieval).</summary>
    public static SourceIngestionJob CreateEmbedding(SourceVersion version, DateTimeOffset now) =>
        new(Guid.NewGuid(), version, IngestionJobKind.Embed, now.ToUniversalTime());

    public static string UnavailableCodeFor(IngestionJobKind kind) =>
        kind == IngestionJobKind.Embed ? EmbeddingUnavailableCode : UnavailableCode;

    public static string FailedCodeFor(IngestionJobKind kind) =>
        kind == IngestionJobKind.Embed ? EmbeddingFailedCode : FailedCode;

    public bool IsActive => State is IngestionJobState.Queued or IngestionJobState.Processing;

    public void Succeed(DateTimeOffset now)
    {
        State = IngestionJobState.Succeeded;
        LeaseExpiresAt = null;
        ErrorCode = null;
        UpdatedAt = now.ToUniversalTime();
    }

    public void Requeue(DateTimeOffset now)
    {
        if (State != IngestionJobState.Failed)
        {
            throw new InvalidOperationException("Only a failed job can be retried.");
        }

        var utcNow = now.ToUniversalTime();
        State = IngestionJobState.Queued;
        Attempts = 0;
        NextAttemptAt = utcNow;
        LeaseExpiresAt = null;
        ErrorCode = null;
        UpdatedAt = utcNow;
    }
}
