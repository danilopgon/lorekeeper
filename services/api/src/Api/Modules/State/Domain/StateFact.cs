namespace Api.Modules.State.Domain;

/// <summary>The statuses a source needs for its facts to enter the state (US-08).</summary>
public enum StateKnowledgeStatus
{
    Occurred,
    Canon
}

/// <summary>
/// The fragment that states a fact, copied when it was proposed: versions and chunks are deleted when the source changes,
/// so none of it is a reference (`03`, StateFact).
/// </summary>
public sealed record CitedFragment(Guid ChunkId, string SourceTitle, string[] HeadingPath, int StartLine, int EndLine, string Text);

/// <summary>A fact the GM accepted about an entity (`03`, StateFact).</summary>
public sealed class StateFact
{
    private StateFact()
    {
        Key = null!;
        Value = null!;
        Fragment = null!;
    }

    private StateFact(StateEntity entity, StateProposal proposal, string key, string value, DateTimeOffset now)
    {
        Id = Guid.NewGuid();
        EntityId = entity.Id;
        CampaignId = entity.CampaignId;
        Key = key;
        Value = value;
        Edited = key != proposal.Key || value != proposal.Value;
        SessionNumber = proposal.SessionNumber;
        KnowledgeStatus = proposal.KnowledgeStatus;
        SourceId = proposal.SourceId;
        SourceVersionId = proposal.SourceVersionId;
        Fragment = proposal.Fragment;
        AcceptedAt = now;
        UpdatedAt = now;
    }

    public Guid Id { get; private set; }
    public Guid EntityId { get; private set; }
    public Guid CampaignId { get; private set; }
    public string Key { get; private set; }
    public string Value { get; private set; }
    public int SessionNumber { get; private set; }
    public StateKnowledgeStatus KnowledgeStatus { get; private set; }
    public Guid SourceId { get; private set; }
    public Guid SourceVersionId { get; private set; }
    public CitedFragment Fragment { get; private set; }
    public bool Edited { get; private set; }
    public Guid? KeptVersionId { get; private set; }
    public bool KeptRemoval { get; private set; }
    public DateTimeOffset AcceptedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Among an entity's facts with one key, the highest is current: latest session, then canon, then last accepted (`03`).</summary>
    public static (int Session, bool IsCanon, DateTimeOffset AcceptedAt) Precedence(
        int sessionNumber, StateKnowledgeStatus status, DateTimeOffset acceptedAt) =>
        (sessionNumber, status == StateKnowledgeStatus.Canon, acceptedAt);

    /// <summary>The fact with the proposal's session, status and citation, as proposed or as the GM corrected it.</summary>
    public static StateFact Accept(StateEntity entity, StateProposal proposal, DateTimeOffset now, string? key = null, string? value = null)
    {
        if (entity.CampaignId != proposal.CampaignId)
        {
            throw new InvalidOperationException("A fact's entity and proposal must belong to one campaign.");
        }

        return new StateFact(entity, proposal, key ?? proposal.Key, value ?? proposal.Value, now.ToUniversalTime());
    }

    /// <summary>Corrects the fact; its citation stays (US-08).</summary>
    public void Edit(string? key, string? value, DateTimeOffset now)
    {
        if ((key ?? Key) == Key && (value ?? Value) == Value)
        {
            return;
        }

        Key = key ?? Key;
        Value = value ?? Value;
        Edited = true;
        UpdatedAt = now.ToUniversalTime();
    }

    /// <summary>Why the fact needs review, derived from its source as it is now (`03`, Review).</summary>
    /// <param name="publishedVersionId">The source's published version, or null when the source is removed.</param>
    public StateFactReview? ReviewAgainst(Guid? publishedVersionId) =>
        publishedVersionId is not { } published ? KeptRemoval ? null : StateFactReview.SourceRemoved
        : published == SourceVersionId || published == KeptVersionId ? null
        : StateFactReview.SourceUpdated;

    /// <summary>Moves the citation to the fragment of the published version that states the fact (`03`, Re-citar).</summary>
    public void Recite(Guid versionId, CitedFragment fragment, DateTimeOffset now)
    {
        SourceVersionId = versionId;
        Fragment = fragment;
        KeptVersionId = null;
        UpdatedAt = now.ToUniversalTime();
    }

    /// <summary>The GM confirms the fact as it is, until the source changes again (`03`, Mantener).</summary>
    public void Keep(Guid? publishedVersionId, DateTimeOffset now)
    {
        if (publishedVersionId is { } published)
        {
            KeptVersionId = published;
        }
        else
        {
            KeptRemoval = true;
        }

        UpdatedAt = now.ToUniversalTime();
    }
}

public enum StateFactReview
{
    SourceUpdated,
    SourceRemoved
}
