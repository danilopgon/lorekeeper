namespace Api.Modules.Sources.Domain;

public enum NotionSyncRunState
{
    Queued,
    Reading,
    Applying,
    Succeeded,
    Failed
}

/// <summary>
/// One sync of a campaign's root, on the ADR-009 mechanism in its own table (`03`, NotionSyncRun). A campaign keeps
/// only its latest run and has at most one that is queued, reading or applying.
/// </summary>
public sealed class NotionSyncRun
{
    public const string UnavailableCode = "notion_unavailable";
    public const string UnauthorizedCode = "notion_unauthorized";
    public const string FailedCode = "notion_sync_failed";

    private NotionSyncRun()
    {
        RootPageId = null!;
        Warnings = "[]";
    }

    public Guid Id { get; private set; }
    public Guid CampaignId { get; private set; }

    /// <summary>The root this run reads, fixed when it is queued.</summary>
    public string RootPageId { get; private set; }

    public NotionSyncRunState State { get; private set; }
    public int Attempts { get; private set; }
    public DateTimeOffset NextAttemptAt { get; private set; }
    public DateTimeOffset? LeaseExpiresAt { get; private set; }

    /// <summary>Set anew by each claim, so a worker whose lease was taken over cannot write for the run any more.</summary>
    public Guid? ClaimId { get; private set; }

    public string? ErrorCode { get; private set; }
    public int PagesFound { get; private set; }
    public int PagesRead { get; private set; }
    public bool Incomplete { get; private set; }
    public int Created { get; private set; }
    public int Updated { get; private set; }
    public int Unchanged { get; private set; }
    public int Removed { get; private set; }
    public int Excluded { get; private set; }
    public int Empty { get; private set; }

    /// <summary>The page warnings as JSON (`06`, <c>NotionSyncRunDto.warnings</c>).</summary>
    public string Warnings { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>When the first attempt was claimed; null while the run waits.</summary>
    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? FinishedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static NotionSyncRun Create(Guid campaignId, string rootPageId, DateTimeOffset now)
    {
        var utcNow = now.ToUniversalTime();
        return new NotionSyncRun
        {
            Id = Guid.NewGuid(),
            CampaignId = campaignId,
            RootPageId = rootPageId,
            State = NotionSyncRunState.Queued,
            NextAttemptAt = utcNow,
            CreatedAt = utcNow,
            UpdatedAt = utcNow
        };
    }
}
