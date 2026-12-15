using Api.Modules.State.Domain;

namespace Api.Modules.State.Application.Proposing;

/// <summary>What a run compares a source with: the campaign's accepted state and the source's earlier proposals.</summary>
public sealed record StateKnowledge(
    IReadOnlyList<KnownEntity> Entities, IReadOnlyList<KnownFact> Facts, IReadOnlyList<EarlierProposal> Proposals)
{
    /// <summary>The fact in force for an entity's key: latest session, then canon, then latest accepted (`03`, Current value).</summary>
    public KnownFact? CurrentFact(Guid entityId, string key) => Facts
        .Where(fact => fact.EntityId == entityId && fact.Key == key)
        .OrderByDescending(fact => fact.SessionNumber)
        .ThenByDescending(fact => fact.KnowledgeStatus == StateKnowledgeStatus.Canon)
        .ThenByDescending(fact => fact.AcceptedAt)
        .FirstOrDefault();

    /// <summary>The campaign's fact keys, most used first.</summary>
    public IReadOnlyList<string> KeysByUse() =>
        [.. Facts.GroupBy(fact => fact.Key, StringComparer.Ordinal)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => group.Key)];
}

public sealed record KnownEntity(Guid Id, StateEntityKind Kind, string Name, IReadOnlyList<string> Aliases)
{
    public bool IsNamed(string matchForm) => Aliases.Prepend(Name).Any(name => StateText.MatchForm(name) == matchForm);
}

public sealed record KnownFact(
    Guid EntityId, string Key, string Value, int SessionNumber, StateKnowledgeStatus KnowledgeStatus, DateTimeOffset AcceptedAt, Guid SourceId);

public sealed record EarlierProposal(
    string EntityName,
    Guid? MatchedEntityId,
    string Key,
    string Value,
    StateProposalState State,
    Guid SourceVersionId,
    int SessionNumber,
    StateKnowledgeStatus KnowledgeStatus)
{
    /// <summary>A pending proposal read from another version, or with another session or status than its source has now (`03`, Stale).</summary>
    public bool IsStale(ProposalSource source) =>
        State == StateProposalState.Pending
        && (SourceVersionId != source.VersionId || SessionNumber != source.SessionNumber || KnowledgeStatus != source.KnowledgeStatus);
}
