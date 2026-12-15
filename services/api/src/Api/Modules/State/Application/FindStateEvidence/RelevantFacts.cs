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

        return [.. entities
            .SelectMany(candidate => candidate.Facts, (candidate, fact) => (
                candidate.Entity,
                Fact: fact,
                Rank: rank.GetValueOrDefault(candidate.Entity.Id, int.MaxValue),
                Shared: SignificantWords($"{fact.Key} {fact.Value}").Count(words.Contains)))
            .Where(candidate => candidate.Rank < int.MaxValue || candidate.Shared > 0)
            .OrderBy(candidate => candidate.Rank)
            .ThenByDescending(candidate => candidate.Shared)
            .ThenByDescending(candidate => candidate.Fact.SessionNumber)
            .ThenBy(candidate => candidate.Entity.Name, StringComparer.Ordinal)
            .ThenBy(candidate => candidate.Fact.Key, StringComparer.Ordinal)
            .Select(candidate => (candidate.Entity, candidate.Fact))];
    }

    private static HashSet<string> SignificantWords(string text) =>
        [.. MentionedEntities.Words(text).Where(word => word.Length >= MentionedEntities.SignificantLetters && !CommonWords.Contains(word))];
}
