using System.Globalization;
using System.Text;
using Api.Modules.Sources.Domain;

namespace Api.Modules.Sources.Application.Notion;

/// <summary>A source's title, knowledge status and session number as a Notion page gives them (`03`, Applying a page).</summary>
public sealed record NotionSourceMetadata(string Title, KnowledgeStatus KnowledgeStatus, int? SessionNumber)
{
    public const string Untitled = "Sin título";
    private const string Ellipsis = "…";
    private const string StatusProperty = "Estado";
    private static readonly string[] SessionProperties = ["Sesión", "Session"];
    private static readonly CompareInfo Comparer = CultureInfo.InvariantCulture.CompareInfo;
    private const CompareOptions IgnoreCaseAndAccents = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    public static NotionSourceMetadata From(NotionPage page)
    {
        var title = CutTitle(page.Title);
        return new NotionSourceMetadata(title, Status(page.Properties), Session(page.Properties) ?? Domain.SessionNumber.Propose(title, null));
    }

    /// <summary>Trimmed and cut to 120 characters at the last space that leaves room for «…» (`12`), or «Sin título».</summary>
    public static string CutTitle(string notionTitle)
    {
        var trimmed = notionTitle.Replace("\0", "", StringComparison.Ordinal).ReplaceLineEndings(" ").Trim();
        if (trimmed.Length == 0)
        {
            return Untitled;
        }

        var runes = trimmed.EnumerateRunes().ToList();
        if (runes.Count <= SourceTitle.MaxLength)
        {
            return trimmed;
        }

        var room = SourceTitle.MaxLength - 1;
        var lastSpace = runes.Take(room + 1).ToList().FindLastIndex(rune => rune.Value == ' ');
        var kept = lastSpace > 0 ? runes.Take(lastSpace) : runes.Take(room);
        var builder = new StringBuilder();
        foreach (var rune in kept)
        {
            builder.Append(rune.ToString());
        }

        return builder.ToString().TrimEnd() + Ellipsis;
    }

    private static KnowledgeStatus Status(IReadOnlyList<NotionProperty> properties)
    {
        var name = properties
            .Where(property => property.Name == StatusProperty)
            .Select(property => property.Value)
            .OfType<NotionChoiceValue>()
            .Select(choice => choice.Name)
            .FirstOrDefault();

        if (name is null)
        {
            return KnowledgeStatus.Unknown;
        }

        if (Comparer.Compare(name.Trim(), "Preparación", IgnoreCaseAndAccents) == 0)
        {
            return KnowledgeStatus.Preparation;
        }

        // Canon is never taken from Notion: only the GM sets it in Lorekeeper (US-06).
        return Comparer.Compare(name.Trim(), "Ocurrido", IgnoreCaseAndAccents) == 0 ? KnowledgeStatus.Occurred : KnowledgeStatus.Unknown;
    }

    private static int? Session(IReadOnlyList<NotionProperty> properties) =>
        SessionProperties
            .SelectMany(name => properties.Where(property => property.Name == name))
            .Select(property => property.Value)
            .OfType<NotionNumberValue>()
            .Select(value => value.Number)
            .Where(number => number is { } n && n == decimal.Truncate(n) && n >= 0 && n <= Domain.SessionNumber.Max)
            .Select(number => (int?)(int)number!.Value)
            .FirstOrDefault();
}
