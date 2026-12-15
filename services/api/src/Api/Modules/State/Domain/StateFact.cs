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

    private StateFact(StateEntity entity, StateProposal proposal, DateTimeOffset now)
    {
        Id = Guid.NewGuid();
        EntityId = entity.Id;
        CampaignId = entity.CampaignId;
        Key = proposal.Key;
        Value = proposal.Value;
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

    /// <summary>The fact as proposed, with the proposal's session, status and citation.</summary>
    public static StateFact Accept(StateEntity entity, StateProposal proposal, DateTimeOffset now)
    {
        if (entity.CampaignId != proposal.CampaignId)
        {
            throw new InvalidOperationException("A fact's entity and proposal must belong to one campaign.");
        }

        return new StateFact(entity, proposal, now.ToUniversalTime());
    }
}
