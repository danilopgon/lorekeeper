namespace Api.Modules.State.Domain;

public enum StateProposalState
{
    Pending,
    Accepted,
    Rejected
}

/// <summary>The version a run reads, with the session and status its source has now.</summary>
public sealed record ProposalSource(Guid CampaignId, Guid SourceId, Guid VersionId, int SessionNumber, StateKnowledgeStatus KnowledgeStatus);

/// <summary>A change to the state that a source states and only the GM may accept (`03`, StateProposal).</summary>
public sealed class StateProposal
{
    private StateProposal()
    {
        EntityName = null!;
        Key = null!;
        Value = null!;
        Fragment = null!;
    }

    public Guid Id { get; private set; }
    public Guid CampaignId { get; private set; }
    public Guid SourceId { get; private set; }
    public Guid SourceVersionId { get; private set; }
    public string EntityName { get; private set; }
    public StateEntityKind Kind { get; private set; }
    public string Key { get; private set; }
    public string Value { get; private set; }
    public Guid? MatchedEntityId { get; private set; }
    public CitedFragment Fragment { get; private set; }

    /// <summary>The proposal's place in its run, so the review lists a source's proposals in fragment order.</summary>
    public int Ordinal { get; private set; }

    public int SessionNumber { get; private set; }
    public StateKnowledgeStatus KnowledgeStatus { get; private set; }
    public StateProposalState State { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }

    /// <summary>The fact it became. Deleting that fact deletes the proposal, so its source may propose it again (`03`).</summary>
    public Guid? AcceptedFactId { get; private set; }

    public static StateProposal Create(
        ProposalSource source, ProposedChange change, Guid? matchedEntityId, int ordinal, DateTimeOffset now) => new()
        {
            Id = Guid.NewGuid(),
            CampaignId = source.CampaignId,
            SourceId = source.SourceId,
            SourceVersionId = source.VersionId,
            EntityName = change.EntityName,
            Kind = change.Kind,
            Key = change.Key,
            Value = change.Value,
            MatchedEntityId = matchedEntityId,
            Fragment = change.Fragment,
            Ordinal = ordinal,
            SessionNumber = source.SessionNumber,
            KnowledgeStatus = source.KnowledgeStatus,
            State = StateProposalState.Pending,
            CreatedAt = now.ToUniversalTime()
        };

    /// <summary>Whether its source still is as it was read: same version, session and status. Otherwise a pending proposal is stale (`03`).</summary>
    public bool IsReadFrom(ProposalSource? source) =>
        source is not null
        && SourceVersionId == source.VersionId
        && SessionNumber == source.SessionNumber
        && KnowledgeStatus == source.KnowledgeStatus;

    /// <summary>Its entity was deleted before the proposal was stored.</summary>
    public void Unmatch() => MatchedEntityId = null;

    public void Accept(StateFact fact, DateTimeOffset now)
    {
        Decide(StateProposalState.Accepted, now);
        AcceptedFactId = fact.Id;
    }

    public void Reject(DateTimeOffset now) => Decide(StateProposalState.Rejected, now);

    private void Decide(StateProposalState decision, DateTimeOffset now)
    {
        if (State != StateProposalState.Pending)
        {
            throw new InvalidOperationException("Only a pending proposal can be accepted or rejected, once.");
        }

        State = decision;
        DecidedAt = now.ToUniversalTime();
    }
}

/// <summary>A change the model read in a fragment, valid by the rules of `03` and `05`.</summary>
/// <param name="Coincide">The known entity the model says it is; the server decides whether to believe it (`05`, Matching).</param>
public sealed record ProposedChange(
    string EntityName, StateEntityKind Kind, string Key, string Value, string? Coincide, CitedFragment Fragment);
