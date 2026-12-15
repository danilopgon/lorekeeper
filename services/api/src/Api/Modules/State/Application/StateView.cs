using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.PublishedSources;
using Api.Modules.State.Application.FindStateEvidence;
using Api.Modules.State.Domain;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.State.Application;

/// <summary>Campaign state as the API shows it: what depends on a source is derived from Sources when it is read (`03`).</summary>
public sealed class StateView(ISender sender, IStateQueries state)
{
    /// <summary>By kind, then name.</summary>
    public async Task<IReadOnlyList<StateEntityDto>> ListEntitiesAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        var published = await GetPublishedAsync(campaignId, cancellationToken);
        var facts = (await state.GetFactsAsync(campaignId, cancellationToken)).ToLookup(fact => fact.EntityId);
        return (await state.GetEntitiesAsync(campaignId, cancellationToken))
            .OrderBy(entity => entity.Kind)
            .ThenBy(entity => StateText.MatchForm(entity.Name), StringComparer.Ordinal)
            .Select(entity => ToDto(entity, facts[entity.Id], published))
            .ToList();
    }

    public async Task<Result<StateEntityDto>> FindEntityAsync(Guid campaignId, Guid entityId, CancellationToken cancellationToken)
    {
        var id = CanonicalUuid.Format(entityId);
        var entities = await ListEntitiesAsync(campaignId, cancellationToken);
        return entities.FirstOrDefault(entity => entity.Id == id) is { } found ? found : StateId.Entity.NotFound;
    }

    public async Task<Result<StateFactDto>> FindFactAsync(Guid campaignId, Guid factId, CancellationToken cancellationToken)
    {
        var id = CanonicalUuid.Format(factId);
        var entities = await ListEntitiesAsync(campaignId, cancellationToken);
        return entities.SelectMany(entity => entity.Facts).FirstOrDefault(fact => fact.Id == id) is { } found ? found : StateId.Fact.NotFound;
    }

    /// <summary>
    /// Each entity with its current facts that need no review. What is current is decided first, so an earlier value never
    /// stands in for a flagged one (US-08).
    /// </summary>
    public async Task<IReadOnlyList<EntityFacts>> ListUsableFactsAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        var facts = (await state.GetFactsAsync(campaignId, cancellationToken)).ToLookup(fact => fact.EntityId);
        if (facts.Count == 0)
        {
            return [];
        }

        var published = await GetPublishedAsync(campaignId, cancellationToken);
        return (await state.GetEntitiesAsync(campaignId, cancellationToken))
            .Select(entity => new EntityFacts(entity, [.. facts[entity.Id]
                .GroupBy(fact => fact.Key, StringComparer.Ordinal)
                .Select(group => group.MaxBy(Precedence)!)
                .Where(fact => Review(fact, published) is null)]))
            .ToList();
    }

    /// <summary>The pending proposals that are not stale, by session, then source, then the order the note states them.</summary>
    public async Task<IReadOnlyList<StateProposalDto>> ListProposalsAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        var published = await GetPublishedAsync(campaignId, cancellationToken);
        var entities = await state.GetEntitiesAsync(campaignId, cancellationToken);
        var facts = (await state.GetFactsAsync(campaignId, cancellationToken)).ToLookup(fact => (fact.EntityId, fact.Key));
        return (await state.GetPendingProposalsAsync(campaignId, cancellationToken))
            .Where(proposal => published.TryGetValue(proposal.SourceId, out var source) && proposal.IsReadFrom(ProposableSource.From(source)))
            .OrderBy(proposal => proposal.SessionNumber)
            .ThenBy(proposal => proposal.Fragment.SourceTitle, StringComparer.Ordinal)
            .ThenBy(proposal => proposal.SourceId)
            .ThenBy(proposal => proposal.Fragment.StartLine)
            .Select(proposal => ToDto(proposal, Match(proposal, entities), facts, published))
            .ToList();
    }

    /// <summary>An entity accepted since the run may have the proposal's name, so the name is looked up again before the stored match.</summary>
    private static StateEntity? Match(StateProposal proposal, IReadOnlyList<StateEntity> entities)
    {
        var form = StateText.MatchForm(proposal.EntityName);
        return entities.FirstOrDefault(entity => entity.Aliases.Prepend(entity.Name).Any(name => StateText.MatchForm(name) == form))
            ?? entities.FirstOrDefault(entity => entity.Id == proposal.MatchedEntityId);
    }

    private async Task<IReadOnlyDictionary<Guid, PublishedSource>> GetPublishedAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        var published = await sender.Send(new ListCampaignPublishedSourcesQuery(campaignId), cancellationToken);
        return published.Value.ToDictionary(source => source.SourceId);
    }

    private static StateEntityDto ToDto(StateEntity entity, IEnumerable<StateFact> facts, IReadOnlyDictionary<Guid, PublishedSource> published)
    {
        var byKey = facts
            .GroupBy(fact => fact.Key, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => group.OrderByDescending(Precedence).ToList())
            .ToList();
        var current = byKey.Select(group => ToDto(group[0], isCurrent: true, published));
        var superseded = byKey.SelectMany(group => group.Skip(1)).OrderByDescending(Precedence).Select(fact => ToDto(fact, isCurrent: false, published));
        return new StateEntityDto(
            CanonicalUuid.Format(entity.Id),
            ToDto(entity.Kind),
            entity.Name,
            entity.Aliases,
            [.. current, .. superseded],
            entity.CreatedAt,
            entity.UpdatedAt);
    }

    private static (int, bool, DateTimeOffset) Precedence(StateFact fact) =>
        StateFact.Precedence(fact.SessionNumber, fact.KnowledgeStatus, fact.AcceptedAt);

    private static StateFactReview? Review(StateFact fact, IReadOnlyDictionary<Guid, PublishedSource> published) =>
        fact.ReviewAgainst(published.GetValueOrDefault(fact.SourceId)?.VersionId);

    private static StateFactDto ToDto(StateFact fact, bool isCurrent, IReadOnlyDictionary<Guid, PublishedSource> published) => new(
        CanonicalUuid.Format(fact.Id),
        fact.Key,
        fact.Value,
        fact.SessionNumber,
        ToDto(fact.KnowledgeStatus),
        isCurrent,
        fact.Edited,
        Review(fact, published) switch
        {
            StateFactReview.SourceUpdated => StateFactReviewDto.SourceUpdated,
            StateFactReview.SourceRemoved => StateFactReviewDto.SourceRemoved,
            _ => null
        },
        ToDto(fact.SourceId, fact.SourceVersionId, fact.Fragment, published),
        fact.AcceptedAt);

    private static StateProposalDto ToDto(
        StateProposal proposal,
        StateEntity? matched,
        ILookup<(Guid EntityId, string Key), StateFact> facts,
        IReadOnlyDictionary<Guid, PublishedSource> published) => new(
        CanonicalUuid.Format(proposal.Id),
        proposal.EntityName,
        ToDto(proposal.Kind),
        proposal.Key,
        proposal.Value,
        matched is null ? null : new StateEntityReferenceDto(CanonicalUuid.Format(matched.Id), matched.Name),
        matched is null ? null : facts[(matched.Id, proposal.Key)].MaxBy(Precedence)?.Value,
        proposal.SessionNumber,
        ToDto(proposal.KnowledgeStatus),
        ToDto(proposal.SourceId, proposal.SourceVersionId, proposal.Fragment, published),
        proposal.CreatedAt);

    private static StateCitationDto ToDto(
        Guid sourceId, Guid versionId, CitedFragment fragment, IReadOnlyDictionary<Guid, PublishedSource> published) => new(
        CanonicalUuid.Format(sourceId),
        fragment.SourceTitle,
        fragment.HeadingPath,
        fragment.StartLine,
        fragment.EndLine,
        fragment.Text,
        !published.TryGetValue(sourceId, out var source) ? StateCitationSourceStateDto.Removed
            : source.VersionId == versionId ? StateCitationSourceStateDto.Available
            : StateCitationSourceStateDto.Updated);

    private static StateEntityKindDto ToDto(StateEntityKind kind) => kind switch
    {
        StateEntityKind.Npc => StateEntityKindDto.Npc,
        StateEntityKind.Place => StateEntityKindDto.Place,
        StateEntityKind.Faction => StateEntityKindDto.Faction,
        _ => StateEntityKindDto.Item
    };

    public static KnowledgeStatusDto ToDto(StateKnowledgeStatus status) =>
        status == StateKnowledgeStatus.Canon ? KnowledgeStatusDto.Canon : KnowledgeStatusDto.Occurred;
}
