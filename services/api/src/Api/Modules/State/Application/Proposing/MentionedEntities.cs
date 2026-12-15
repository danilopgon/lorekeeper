using System.Text.RegularExpressions;
using Api.Modules.State.Domain;

namespace Api.Modules.State.Application.Proposing;

/// <summary>
/// The entities a text may be about (`05`, State proposals, Input): those whose whole name or alias, or any word of four
/// or more letters of them, occurs in it as whole words, most mentioned first.
/// </summary>
public static partial class MentionedEntities
{
    public const int Limit = 50;
    public const int SignificantLetters = 4;

    public static IReadOnlyList<KnownEntity> In(string text, IReadOnlyList<KnownEntity> entities)
    {
        var words = Words(text);
        var frequency = words.GroupBy(word => word, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);

        return [.. entities
            .Select(entity => (Entity: entity, Mentions: Mentions(entity, words, frequency)))
            .Where(candidate => candidate.Mentions > 0)
            .OrderByDescending(candidate => candidate.Mentions)
            .ThenBy(candidate => candidate.Entity.Name, StringComparer.Ordinal)
            .Take(Limit)
            .Select(candidate => candidate.Entity)];
    }

    private static int Mentions(KnownEntity entity, List<string> text, Dictionary<string, int> frequency)
    {
        var names = entity.Aliases.Prepend(entity.Name).Select(Words).Where(name => name.Count > 0).ToList();
        var significant = names.SelectMany(name => name).Where(word => word.Length >= SignificantLetters).Distinct(StringComparer.Ordinal);

        // A name with a significant word is already counted by that word; only short names need the whole sequence.
        var shortNames = names.Where(name => name.All(word => word.Length < SignificantLetters));
        return significant.Sum(word => frequency.GetValueOrDefault(word)) + shortNames.Sum(name => Occurrences(text, name));
    }

    private static int Occurrences(List<string> text, List<string> name) =>
        Enumerable.Range(0, Math.Max(0, text.Count - name.Count + 1))
            .Count(start => name.Index().All(word => text[start + word.Index] == word.Item));

    /// <summary>The words of a text in match form.</summary>
    public static List<string> Words(string text) => [.. Word().Matches(StateText.MatchForm(text)).Select(match => match.Value)];

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex Word();
}
