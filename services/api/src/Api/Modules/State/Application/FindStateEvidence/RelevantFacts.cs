using Api.Modules.State.Application.Proposing;
using Api.Modules.State.Domain;

namespace Api.Modules.State.Application.FindStateEvidence;

/// <summary>An entity and its facts that Chat may use.</summary>
public sealed record EntityFacts(StateEntity Entity, IReadOnlyList<StateFact> Facts);

/// <summary>The facts a question may be about, best first (`05`, Accepted facts in Chat, Which facts).</summary>
public static class RelevantFacts
{
    /// <summary>Words of four or more letters that say nothing about a fact, in match form (`05`, Common words).</summary>
    private static readonly HashSet<string> CommonWords =
    [
        "como", "cual", "cuales", "cuando", "cuanto", "cuanta", "cuantos", "cuantas", "desde", "donde", "esta", "este", "estan",
        "estar", "estos", "estas", "ellos", "ellas", "entre", "hace", "hacia", "hasta", "para", "pero", "porque", "quien", "quienes",
        "sido", "sobre", "tiene", "tienen", "todo", "toda", "todos", "todas", "ahora", "sigue", "sesion", "campana"
    ];

    public static IReadOnlyList<(StateEntity Entity, StateFact Fact)> In(string text, IReadOnlyList<EntityFacts> entities)
    {
        var known = entities.Select(candidate => candidate.Entity)
            .Select(entity => new KnownEntity(entity.Id, entity.Kind, entity.Name, entity.Aliases))
            .ToList();
        var rank = MentionedEntities.In(text, known).Index().ToDictionary(mentioned => mentioned.Item.Id, mentioned => mentioned.Index);
        var words = SignificantWords(text);

        var candidates = entities.Select(candidate => (
            candidate.Entity,
            IsNamed: rank.ContainsKey(candidate.Entity.Id),
            Rank: rank.GetValueOrDefault(candidate.Entity.Id),
            Facts: candidate.Facts
                .Select(fact => (Fact: fact, Shared: SignificantWords($"{fact.Key} {fact.Value}").Count(words.Contains)))
                .OrderByDescending(fact => fact.Shared)
                .ThenByDescending(fact => fact.Fact.SessionNumber)
                .ThenBy(fact => fact.Fact.Key, StringComparer.Ordinal)
                .ToList())).ToList();

        // By turns, so that one entity with many facts never leaves another named one without any.
        var named = candidates
            .Where(candidate => candidate.IsNamed)
            .SelectMany(candidate => candidate.Facts.Index(), (candidate, fact) => (candidate.Entity, candidate.Rank, Turn: fact.Index, fact.Item.Fact))
            .OrderBy(found => found.Turn)
            .ThenBy(found => found.Rank)
            .Select(found => (found.Entity, found.Fact));
        var sharingWords = candidates
            .Where(candidate => !candidate.IsNamed)
            .SelectMany(candidate => candidate.Facts, (candidate, fact) => (candidate.Entity, fact.Fact, fact.Shared))
            .Where(found => found.Shared > 0)
            .OrderByDescending(found => found.Shared)
            .ThenByDescending(found => found.Fact.SessionNumber)
            .ThenBy(found => found.Entity.Name, StringComparer.Ordinal)
            .Select(found => (found.Entity, found.Fact));
        return [.. named, .. sharingWords];
    }

    private static HashSet<string> SignificantWords(string text) =>
        [.. MentionedEntities.Words(text).Where(word => word.Length >= MentionedEntities.SignificantLetters && !CommonWords.Contains(word))];
}
