namespace Api.Modules.State.Domain;

public enum StateProposalRunState
{
    Queued,
    Processing,
    Succeeded,
    Failed
}

/// <summary>The reading of one published version for proposals, on the ADR-009 mechanism (`03`, StateProposalRun).</summary>
public sealed class StateProposalRun
{
    public const string UnavailableCode = "state_proposals_unavailable";
    public const string FailedCode = "state_proposals_failed";

    private StateProposalRun()
    {
    }

    public Guid Id { get; private set; }
    public Guid CampaignId { get; private set; }
    public Guid SourceId { get; private set; }
    public Guid SourceVersionId { get; private set; }
    public StateProposalRunState State { get; private set; }
    public int Attempts { get; private set; }
    public DateTimeOffset NextAttemptAt { get; private set; }
    public DateTimeOffset? LeaseExpiresAt { get; private set; }

    /// <summary>Set anew by each claim, so a worker whose lease was taken over cannot write for the run any more.</summary>
    public Guid? ClaimId { get; private set; }

    public string? ErrorCode { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static StateProposalRun Create(Guid campaignId, Guid sourceId, Guid sourceVersionId, DateTimeOffset now)
    {
        var utcNow = now.ToUniversalTime();
        return new StateProposalRun
        {
            Id = Guid.NewGuid(),
            CampaignId = campaignId,
            SourceId = sourceId,
            SourceVersionId = sourceVersionId,
            State = StateProposalRunState.Queued,
            NextAttemptAt = utcNow,
            CreatedAt = utcNow,
            UpdatedAt = utcNow
        };
    }
}

/// <summary>When State was enabled: only versions published later propose on their own. The first migration writes the one row.</summary>
public sealed record StateActivation(int Id, DateTimeOffset EnabledAt);

/// <summary>A published version State has already considered; it never gets another automatic run (`03`).</summary>
public sealed record SeenSourceVersion(Guid SourceVersionId, Guid CampaignId, Guid SourceId, DateTimeOffset SeenAt);
