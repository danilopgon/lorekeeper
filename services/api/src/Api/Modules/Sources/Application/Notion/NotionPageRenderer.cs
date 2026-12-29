using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Api.Modules.Sources.Application.Notion;

/// <param name="Text">The source text: property lines, a blank line, then the blocks as Markdown.</param>
/// <param name="Unsupported">How many blocks of each unsupported type the page has, by type, in ordinal order.</param>
/// <param name="UnreadableSyncedBlock">Whether a synced copy's original could not be read.</param>
public sealed record RenderedNotionPage(string Text, IReadOnlyDictionary<string, int> Unsupported, bool UnreadableSyncedBlock);

/// <summary>
/// Renders a page's properties and blocks as Markdown by the rules in `03` (Notion, Rendering). The output depends
/// only on its inputs, so an unchanged page always gives the same text and content hash.
/// </summary>
public static partial class NotionPageRenderer
{
    private const string Divider = "* * *";

    private static readonly HashSet<string> SilentTypes = new(StringComparer.Ordinal)
    {
        "child_page", "child_database", "link_to_page", "breadcrumb", "table_of_contents"
    };

    /// <param name="relatedTitle">The title of a related page, or null when the relation must leave it out (`03`).</param>
    public static RenderedNotionPage Render(
        IReadOnlyList<NotionProperty> properties,
        IReadOnlyList<NotionBlock> blocks,
        Func<string, string?> relatedTitle)
    {
        var body = RenderBody(blocks);
        return body with { Text = Compose(properties, body.Text, relatedTitle) };
    }

    /// <summary>
    /// The blocks alone, which need nothing from other pages: a sync renders them as each page is read and keeps
    /// the properties for <see cref="Compose"/>, once every related title is known (`03`).
    /// </summary>
    public static RenderedNotionPage RenderBody(IReadOnlyList<NotionBlock> blocks)
    {
        var state = new RenderState();
        return new RenderedNotionPage(JoinUnits(RenderBlocks(blocks, state)), state.Unsupported, state.UnreadableSyncedBlock);
    }

    /// <summary>The source text: the property lines, a blank line, then the body from <see cref="RenderBody"/>.</summary>
    /// <param name="relatedTitle">The title of a related page, or null when the relation must leave it out (`03`).</param>
    public static string Compose(IReadOnlyList<NotionProperty> properties, string body, Func<string, string?> relatedTitle)
    {
        var propertyLines = RenderProperties(properties, relatedTitle);
        return propertyLines.Count == 0
            ? body
            : string.Join('\n', propertyLines) + (body.Length == 0 ? "" : "\n\n" + body);
    }

    private static List<string> RenderProperties(IReadOnlyList<NotionProperty> properties, Func<string, string?> relatedTitle) =>
        [.. properties
            .Select(property => (property.Name, Value: PropertyText(property.Value, relatedTitle)))
            .Where(property => !string.IsNullOrWhiteSpace(property.Value))
            .OrderBy(property => property.Name, StringComparer.Ordinal)
            .Select(property => $"{EscapeLineStart(OneLine(property.Name))}: {property.Value}")];

    private static string? PropertyText(NotionPropertyValue value, Func<string, string?> relatedTitle) => value switch
    {
        NotionTextValue text => OneLine(Inline(text.Text, escapeLineStarts: false)),
        NotionChoiceValue choice => OneLine(choice.Name),
        NotionChoicesValue choices => string.Join(", ", choices.Names.Select(OneLine).Where(name => name.Length > 0)),
        NotionNumberValue { Number: { } number } => number.ToString(CultureInfo.InvariantCulture),
        NotionDateValue { Start: { } start } date => date.End is { } end ? $"{start} → {end}" : start,
        NotionCheckboxValue checkbox => checkbox.Checked ? "Sí" : "No",
        NotionPlainValue plain => OneLine(plain.Value),
        NotionRelationValue relation => string.Join(", ", relation.PageIds.Select(relatedTitle).OfType<string>().Select(OneLine).Where(title => title.Length > 0)),
        _ => null
    };

    private static string OneLine(string? value) => (value ?? "").ReplaceLineEndings(" ").Trim();

    private static string EscapeLineStart(string line)
    {
        var atLineStart = true;
        return EscapeLineStarts(line, ref atLineStart);
    }

    private static string JoinUnits(List<Unit> units)
    {
        var builder = new StringBuilder();
        Unit? previous = null;
        foreach (var unit in units)
        {
            if (previous is not null)
            {
                builder.Append(previous.Value.ListItem && unit.ListItem ? "\n" : "\n\n");
            }

            builder.Append(unit.Text);
            previous = unit;
        }

        return builder.ToString();
    }

    private readonly record struct Unit(string Text, bool ListItem = false);

    private sealed class RenderState
    {
        public SortedDictionary<string, int> Unsupported { get; } = new(StringComparer.Ordinal);

        public bool UnreadableSyncedBlock { get; set; }

        public void Count(string type) => Unsupported[type] = Unsupported.GetValueOrDefault(type) + 1;
    }

    private static List<Unit> RenderBlocks(IReadOnlyList<NotionBlock> blocks, RenderState state)
    {
        var units = new List<Unit>();
        var number = 0;
        foreach (var block in blocks)
        {
            number = block.Type == "numbered_list_item" ? number + 1 : 0;
            units.AddRange(RenderBlock(block, number, state));
        }

        return units;
    }

    private static IEnumerable<Unit> RenderBlock(NotionBlock block, int number, RenderState state)
    {
        switch (block.Type)
        {
            case "heading_1" or "heading_2" or "heading_3":
                var level = block.Type[^1] - '0';
                yield return new Unit(new string('#', level) + " " + OneLine(Inline(block.Text)));
                foreach (var child in RenderBlocks(block.Children, state))
                {
                    yield return child;
                }

                break;

            case "paragraph":
                if (Inline(block.Text) is { Length: > 0 } paragraph)
                {
                    yield return new Unit(paragraph);
                }

                foreach (var child in RenderBlocks(block.Children, state))
                {
                    yield return child;
                }

                break;

            case "bulleted_list_item" or "numbered_list_item" or "to_do":
                var marker = block.Type switch
                {
                    "bulleted_list_item" => "- ",
                    "numbered_list_item" => $"{number.ToString(CultureInfo.InvariantCulture)}. ",
                    _ => block.Checked ? "- [x] " : "- [ ] "
                };
                yield return new Unit(ListItem(marker, block, state), ListItem: true);
                break;

            case "quote" or "callout":
                var quoted = new List<Unit>();
                if (Inline(block.Text) is { Length: > 0 } quote)
                {
                    quoted.Add(new Unit(quote));
                }

                quoted.AddRange(RenderBlocks(block.Children, state));
                if (quoted.Count > 0)
                {
                    yield return new Unit(Prefix(JoinUnits(quoted), "> ", ">"));
                }

                break;

            case "toggle" or "column_list" or "column" or "synced_block":
                if (block.Unreadable)
                {
                    state.UnreadableSyncedBlock = true;
                    break;
                }

                if (Inline(block.Text) is { Length: > 0 } title)
                {
                    yield return new Unit(title);
                }

                foreach (var child in RenderBlocks(block.Children, state))
                {
                    yield return child;
                }

                break;

            case "code":
                var code = string.Concat(block.Text.Select(run => run.PlainText)).ReplaceLineEndings("\n");
                var fence = new string('`', Math.Max(3, LongestBacktickRun(code) + 1));
                yield return new Unit($"{fence}\n{code}\n{fence}");
                break;

            case "table":
                if (Table(block) is { Length: > 0 } table)
                {
                    yield return new Unit(table);
                }

                break;

            case "divider":
                yield return new Unit(Divider);
                break;

            case "image":
                state.Count(block.Type);
                if (Inline(block.Caption ?? []) is { Length: > 0 } caption)
                {
                    yield return new Unit(caption);
                }

                break;

            case var silent when SilentTypes.Contains(silent):
                break;

            default:
                // Known unsupported types and any type Notion adds later are reported, never dropped silently.
                state.Count(block.Type);
                break;
        }
    }

    private static string ListItem(string marker, NotionBlock block, RenderState state)
    {
        var text = Inline(block.Text);
        var builder = new StringBuilder(marker + Indent(text, "  ", firstLine: false));
        var children = RenderBlocks(block.Children, state);
        if (children.Count > 0)
        {
            builder.Append('\n').Append(Indent(JoinUnits(children), "  ", firstLine: true));
        }

        return builder.ToString();
    }

    private static string Table(NotionBlock table)
    {
        var rows = table.Children
            .Where(row => row.Type == "table_row")
            .Select(row => "| " + string.Join(" | ", (row.Cells ?? []).Select(Cell)) + " |")
            .ToList();
        if (rows.Count > 0 && table.HasColumnHeader)
        {
            var columns = table.Children.First(row => row.Type == "table_row").Cells?.Count ?? 0;
            rows.Insert(1, "|" + string.Concat(Enumerable.Repeat(" --- |", columns)));
        }

        return string.Join('\n', rows);
    }

    private static string Cell(IReadOnlyList<NotionText> cell) =>
        OneLine(Inline(cell, escapeLineStarts: false)).Replace("|", "\\|", StringComparison.Ordinal);

    private static int LongestBacktickRun(string text) =>
        BacktickRun().Matches(text).Select(match => match.Length).DefaultIfEmpty(0).Max();

    private static string Prefix(string text, string prefix, string emptyLinePrefix) =>
        string.Join('\n', text.Split('\n').Select(line => line.Length == 0 ? emptyLinePrefix : prefix + line));

    private static string Indent(string text, string indent, bool firstLine)
    {
        var lines = text.Split('\n');
        return string.Join('\n', lines.Select((line, index) => (index > 0 || firstLine) && line.Length > 0 ? indent + line : line));
    }

    /// <summary>
    /// Inline text as Markdown. Escaping looks at Notion's own text: a line that would start a block gets a
    /// backslash before Lorekeeper adds its bold, italic or code markers (`03`, Rendering).
    /// </summary>
    private static string Inline(IReadOnlyList<NotionText> runs, bool escapeLineStarts = true)
    {
        var builder = new StringBuilder();
        var atLineStart = true;
        foreach (var run in runs)
        {
            if (run.Kind == NotionTextKind.PersonMention)
            {
                continue;
            }

            var text = run.PlainText.ReplaceLineEndings("\n");
            if (escapeLineStarts && !run.Code)
            {
                text = EscapeLineStarts(text, ref atLineStart);
            }
            else if (text.Length > 0)
            {
                atLineStart = text[^1] == '\n';
            }

            builder.Append(Decorate(text, run));
        }

        return builder.ToString().Trim();
    }

    private static string EscapeLineStarts(string text, ref bool atLineStart)
    {
        var builder = new StringBuilder(text.Length);
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (atLineStart && !char.IsWhiteSpace(character))
            {
                atLineStart = false;
                if (BlockMarker().IsMatch(text.AsSpan(index)))
                {
                    builder.Append('\\');
                }
            }

            builder.Append(character);
            if (character == '\n')
            {
                atLineStart = true;
            }
        }

        return builder.ToString();
    }

    private static string Decorate(string text, NotionText run)
    {
        if (!(run.Bold || run.Italic || run.Code) || text.Trim().Length == 0)
        {
            return text;
        }

        var core = text.Trim();
        var leading = text[..(text.Length - text.TrimStart().Length)];
        var trailing = text[text.TrimEnd().Length..];
        if (run.Code)
        {
            core = $"`{core}`";
        }

        if (run.Italic)
        {
            core = $"*{core}*";
        }

        if (run.Bold)
        {
            core = $"**{core}**";
        }

        return leading + core + trailing;
    }

    [GeneratedRegex("`+")]
    private static partial Regex BacktickRun();

    [GeneratedRegex(@"\A(?:[#>+*=|~`-]|[0-9]+[.)])")]
    private static partial Regex BlockMarker();
}
