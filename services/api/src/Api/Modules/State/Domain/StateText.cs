using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Api.SharedKernel;

namespace Api.Modules.State.Domain;

/// <summary>The text rules of campaign state (`03`, Campaign state). Each parser returns null for an invalid text.</summary>
public static partial class StateText
{
    public const int MaxNameLength = 120;
    public const int MaxKeyLength = 60;
    public const int MaxValueLength = 300;

    private const char NullCharacter = (char)0;

    public static string? ParseName(string? value) => Parse(value, MaxNameLength);

    public static string? ParseValue(string? value) => Parse(value, MaxValueLength);

    /// <summary>Trimmed, lower case, with inner whitespace collapsed to one space (US-08).</summary>
    public static string? ParseKey(string? value) =>
        value is null ? null : Parse(Whitespace().Replace(value.Trim(), " ").ToLowerInvariant(), MaxKeyLength);

    public static StateEntityKind? ParseKind(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "npc" => StateEntityKind.Npc,
        "place" => StateEntityKind.Place,
        "faction" => StateEntityKind.Faction,
        "item" => StateEntityKind.Item,
        _ => null
    };

    /// <summary>The match form: names that differ only in case, accents or surrounding space are the same name (`03`).</summary>
    public static string MatchForm(string text)
    {
        // Noncharacters and lone surrogates, which a note may contain, would make Normalize throw.
        var valid = string.Concat(text.EnumerateRunes().Where(rune => (rune.Value & 0xFFFE) != 0xFFFE));
        var letters = valid.Trim().Normalize(NormalizationForm.FormD)
            .Where(character => CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark);
        return string.Concat(letters).Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }

    private static string? Parse(string? value, int maxLength)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) || UnicodeScalars.Count(trimmed) > maxLength || trimmed.Contains(NullCharacter) ? null : trimmed;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
