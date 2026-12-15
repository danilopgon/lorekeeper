using Api.Modules.State.Domain;

namespace Api.Modules.State.Application.Proposing;

/// <summary>The new proposals of a run, and how many changes were left out as already known or already proposed.</summary>
public sealed record ProposalResolution(IReadOnlyList<StateProposal> Proposals, int Repeated)
{
    /// <param name="offered">The mentioned entities: the only ones the model's <c>coincide</c> may name (`05`, Matching).</param>
    public static ProposalResolution Resolve(
        IReadOnlyList<ProposedChange> changes, IReadOnlyList<KnownEntity> offered, StateKnowledge knowledge, ProposalSource source, DateTimeOffset now)
    {
        var offeredIds = offered.Select(entity => entity.Id).ToHashSet();
        var offeredNow = knowledge.Entities.Where(entity => offeredIds.Contains(entity.Id)).ToList();
        var known = AlreadyStated(knowledge, source);
        var proposals = new List<StateProposal>();
        foreach (var change in changes)
        {
            var matched = Named(knowledge.Entities, change.EntityName)
                ?? (change.Coincide is null ? null : Named(offeredNow, change.Coincide));
            var isCurrent = matched is not null
                && knowledge.CurrentFact(matched.Id, change.Key) is { } current
                && StateText.MatchForm(current.Value) == StateText.MatchForm(change.Value);

            // Adding it also makes a later repeat within the run known.
            if (known.Add(new Statement(Subject(matched, change.EntityName), change.Key, StateText.MatchForm(change.Value))) && !isCurrent)
            {
                proposals.Add(StateProposal.Create(source, change, matched?.Id, proposals.Count, now));
            }
        }

        return new ProposalResolution(proposals, changes.Count - proposals.Count);
    }

    /// <summary>
    /// What this source already stated (`03`, Not proposed again): its accepted facts, current or superseded, and its
    /// proposals, decided or still pending. Stale ones do not count, because the run replaces them.
    /// </summary>
    private static HashSet<Statement> AlreadyStated(StateKnowledge knowledge, ProposalSource source)
    {
        var entities = knowledge.Entities.ToDictionary(entity => entity.Id);
        var facts = knowledge.Facts
            .Where(fact => fact.SourceId == source.SourceId)
            .Select(fact => new Statement(fact.EntityId.ToString(), fact.Key, StateText.MatchForm(fact.Value)));
        var proposals = knowledge.Proposals
            .Where(proposal => !proposal.IsStale(source))
            .Select(proposal => new Statement(
                Subject(
                    Named(knowledge.Entities, proposal.EntityName)
                        ?? (proposal.MatchedEntityId is { } id ? entities.GetValueOrDefault(id) : null),
                    proposal.EntityName),
                proposal.Key,
                StateText.MatchForm(proposal.Value)));
        return [.. facts, .. proposals];
    }

    private static KnownEntity? Named(IReadOnlyList<KnownEntity> entities, string name)
    {
        var form = StateText.MatchForm(name);
        return entities.FirstOrDefault(entity => entity.IsNamed(form));
    }

    private static string Subject(KnownEntity? entity, string name) => entity?.Id.ToString() ?? $"name:{StateText.MatchForm(name)}";

    /// <summary>A fact as the state compares it: whom it is about, its key and its value in match form.</summary>
    private sealed record Statement(string Subject, string Key, string Value);
}
