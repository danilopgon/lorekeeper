using Api.Modules.State.Domain;

namespace Api.Modules.State.Application.Proposing;

/// <summary>The new proposals of a run, and how many changes were left out as already known or already proposed.</summary>
public sealed record ProposalResolution(IReadOnlyList<StateProposal> Proposals, int Repeated)
{
    /// <param name="offered">The entities the prompt listed: the only ones the model's <c>coincide</c> may name (`05`, Matching).</param>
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

            var statements = Statements(change.EntityName, matched?.Id, change.Key, change.Value);
            var isRepeated = statements.Any(known.Contains);

            // A later repeat within the run is then known too.
            known.UnionWith(statements);
            if (!isRepeated && !isCurrent)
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
        var facts = knowledge.Facts
            .Where(fact => fact.SourceId == source.SourceId)
            .Select(fact => new Statement(Subject(fact.EntityId), fact.Key, StateText.MatchForm(fact.Value)));
        var proposals = knowledge.Proposals
            .Where(proposal => !proposal.IsStale(source))
            .SelectMany(proposal => Statements(
                proposal.EntityName,
                Named(knowledge.Entities, proposal.EntityName)?.Id ?? proposal.MatchedEntityId,
                proposal.Key,
                proposal.Value));
        return [.. facts, .. proposals];
    }

    private static KnownEntity? Named(IReadOnlyList<KnownEntity> entities, string name)
    {
        var form = StateText.MatchForm(name);
        return entities.FirstOrDefault(entity => entity.IsNamed(form));
    }

    /// <summary>
    /// The same change under its written name and under its entity: the model may name the entity in <c>coincide</c> in
    /// one run and not in the next, so either one makes a repeat.
    /// </summary>
    private static IReadOnlyList<Statement> Statements(string name, Guid? entityId, string key, string value)
    {
        var form = StateText.MatchForm(value);
        var byName = new Statement($"name:{StateText.MatchForm(name)}", key, form);
        return entityId is { } id ? [byName, new Statement(Subject(id), key, form)] : [byName];
    }

    private static string Subject(Guid entityId) => entityId.ToString();

    /// <summary>A fact as the state compares it: whom it is about, its key and its value in match form.</summary>
    private sealed record Statement(string Subject, string Key, string Value);
}
