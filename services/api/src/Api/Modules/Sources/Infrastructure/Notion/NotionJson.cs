using System.Text.Json;
using Api.Modules.Sources.Application.Notion;

namespace Api.Modules.Sources.Infrastructure.Notion;

/// <summary>
/// Parses Notion's JSON (version <see cref="NotionApiClient.Version"/>) into the reader's types. A shape it does not
/// expect throws <see cref="InvalidOperationException"/>, <see cref="KeyNotFoundException"/> or
/// <see cref="FormatException"/>, which the client reports as <see cref="NotionErrors.Failed"/>.
/// </summary>
public static class NotionJson
{
    /// <param name="CutPropertyId">Set when Notion returned the value cut (<c>has_more</c>) and it must be read whole.</param>
    public sealed record ParsedProperty(NotionProperty Property, string? CutPropertyId);

    /// <param name="Properties">Without the title, which is <see cref="NotionPage.Title"/>.</param>
    /// <param name="CutTitleId">Set when Notion returned the title cut (<c>has_more</c>) and it must be read whole.</param>
    public sealed record ParsedPage(NotionPage Page, IReadOnlyList<ParsedProperty> Properties, string? CutTitleId = null);

    public sealed record Listing<T>(IReadOnlyList<T> Items, string? NextCursor);

    public static Listing<T> List<T>(JsonElement root, Func<JsonElement, T> item)
    {
        Expect(root, "object", "list");
        return new Listing<T>([.. root.GetProperty("results").EnumerateArray().Select(item)], NextCursor(root));
    }

    /// <param name="Incomplete">Notion's <c>request_status</c> says it stopped before the end.</param>
    public sealed record QueryPage(IReadOnlyList<ParsedPage> Items, string? NextCursor, bool Incomplete);

    public static QueryPage Query(JsonElement root)
    {
        var list = List(root, Page);
        var incomplete = root.TryGetProperty("request_status", out var status)
            && status.ValueKind == JsonValueKind.Object
            && status.TryGetProperty("type", out var type)
            && type.GetString() == "incomplete";
        return new QueryPage(list.Items, list.NextCursor, incomplete);
    }

    /// <summary>
    /// The names of a data source's title and of the properties Lorekeeper writes, for <c>filter_properties</c>.
    /// Names, not ids: Notion's ids arrive percent-encoded, so escaping them for a query string is ambiguous.
    /// </summary>
    public static IReadOnlyList<string> ReadPropertyNames(JsonElement dataSource)
    {
        Expect(dataSource, "object", "data_source");
        return [.. dataSource.GetProperty("properties").EnumerateObject()
            .Where(property => ReadTypes.Contains(property.Value.GetProperty("type").GetString()!))
            .Select(property => property.Name)];
    }

    private static readonly HashSet<string> ReadTypes = new(StringComparer.Ordinal)
    {
        "title", "rich_text", "select", "status", "multi_select", "number", "date", "checkbox", "url", "email", "phone_number", "relation"
    };

    public static string? NextCursor(JsonElement root) =>
        root.TryGetProperty("has_more", out var more) && more.GetBoolean() ? root.GetProperty("next_cursor").GetString() : null;

    public static ParsedPage Page(JsonElement page)
    {
        Expect(page, "object", "page");
        var title = "";
        string? cutTitle = null;
        var properties = new List<ParsedProperty>();
        foreach (var property in page.GetProperty("properties").EnumerateObject())
        {
            var type = property.Value.GetProperty("type").GetString()!;
            if (type == "title")
            {
                title = string.Concat(RichText(property.Value.GetProperty("title")).Select(text => text.PlainText));
                cutTitle = CutId(property.Value);
                continue;
            }

            properties.Add(new ParsedProperty(new NotionProperty(property.Name, Property(type, property.Value)), CutId(property.Value)));
        }

        var inTrash = Flag(page, "in_trash") || Flag(page, "archived");
        var parsed = new NotionPage(Id(page), title, inTrash, [.. properties.Select(property => property.Property)]);
        return new ParsedPage(parsed, properties, cutTitle);
    }

    private static string? CutId(JsonElement property) =>
        property.TryGetProperty("has_more", out var more) && more.GetBoolean() ? property.GetProperty("id").GetString() : null;

    /// <summary>A property's value from the items of the property endpoint, read whole.</summary>
    public static NotionPropertyValue PropertyItems(NotionPropertyValue cut, IReadOnlyList<JsonElement> items) => cut switch
    {
        NotionRelationValue => new NotionRelationValue([.. items.Select(item => Id(item.GetProperty("relation")))]),
        NotionTextValue => new NotionTextValue([.. items.SelectMany(item =>
        {
            var type = item.GetProperty("type").GetString()!;
            return RichText([item.GetProperty(type)]);
        })]),
        _ => cut
    };

    public static (NotionBlock Block, bool HasChildren) Block(JsonElement block)
    {
        Expect(block, "object", "block");
        var type = block.GetProperty("type").GetString()!;
        var content = block.TryGetProperty(type, out var value) && value.ValueKind == JsonValueKind.Object ? value : default;
        var parsed = new NotionBlock(
            Id(block),
            type,
            Text: Texts(content, "rich_text"),
            Children: [],
            Caption: content.ValueKind == JsonValueKind.Object && content.TryGetProperty("caption", out _) ? Texts(content, "caption") : null,
            Checked: content.ValueKind == JsonValueKind.Object && Flag(content, "checked"),
            HasColumnHeader: content.ValueKind == JsonValueKind.Object && Flag(content, "has_column_header"),
            Cells: type == "table_row" ? [.. content.GetProperty("cells").EnumerateArray().Select(cell => RichText(cell))] : null,
            ChildTitle: type is "child_page" or "child_database" ? content.GetProperty("title").GetString() : null,
            // A copy of an original not shared with the integration is listed without children (`06`, checked by hand).
            Unreadable: type == "synced_block" && !Flag(block, "has_children")
                && content.ValueKind == JsonValueKind.Object && content.TryGetProperty("synced_from", out var from) && from.ValueKind == JsonValueKind.Object);
        return (parsed, Flag(block, "has_children"));
    }

    public static IReadOnlyList<string> DataSourceIds(JsonElement database)
    {
        Expect(database, "object", "database");
        return [.. database.GetProperty("data_sources").EnumerateArray().Select(Id)];
    }

    private static NotionPropertyValue Property(string type, JsonElement property)
    {
        var value = property.TryGetProperty(type, out var content) ? content : default;
        return type switch
        {
            "rich_text" => new NotionTextValue(RichText(value)),
            "select" or "status" => new NotionChoiceValue(value.ValueKind == JsonValueKind.Object ? value.GetProperty("name").GetString() : null),
            "multi_select" => new NotionChoicesValue([.. value.EnumerateArray().Select(option => option.GetProperty("name").GetString() ?? "")]),
            "number" => new NotionNumberValue(value.ValueKind == JsonValueKind.Number ? value.GetDecimal() : null),
            "date" => value.ValueKind == JsonValueKind.Object
                ? new NotionDateValue(value.GetProperty("start").GetString(), value.TryGetProperty("end", out var end) ? end.GetString() : null)
                : new NotionDateValue(null, null),
            "checkbox" => new NotionCheckboxValue(value.GetBoolean()),
            "url" or "email" or "phone_number" => new NotionPlainValue(value.ValueKind == JsonValueKind.String ? value.GetString() : null),
            "relation" => new NotionRelationValue([.. value.EnumerateArray().Select(Id)]),
            _ => new NotionIgnoredValue(type)
        };
    }

    private static IReadOnlyList<NotionText> Texts(JsonElement content, string name) =>
        content.ValueKind == JsonValueKind.Object && content.TryGetProperty(name, out var texts) ? RichText(texts) : [];

    private static IReadOnlyList<NotionText> RichText(JsonElement texts) => RichText(texts.EnumerateArray());

    private static IReadOnlyList<NotionText> RichText(IEnumerable<JsonElement> texts) =>
        [.. texts.Select(text =>
        {
            var annotations = text.TryGetProperty("annotations", out var found) ? found : default;
            return new NotionText(
                text.GetProperty("plain_text").GetString() ?? "",
                Kind(text),
                Bold: annotations.ValueKind == JsonValueKind.Object && Flag(annotations, "bold"),
                Italic: annotations.ValueKind == JsonValueKind.Object && Flag(annotations, "italic"),
                Code: annotations.ValueKind == JsonValueKind.Object && Flag(annotations, "code"));
        })];

    private static NotionTextKind Kind(JsonElement text) => text.GetProperty("type").GetString() switch
    {
        "text" => NotionTextKind.Text,
        "equation" => NotionTextKind.Equation,
        "mention" => text.GetProperty("mention").GetProperty("type").GetString() switch
        {
            "page" => NotionTextKind.PageMention,
            "date" => NotionTextKind.DateMention,
            "user" => NotionTextKind.PersonMention,
            _ => NotionTextKind.OtherMention
        },
        _ => NotionTextKind.OtherMention
    };

    private static string Id(JsonElement element) => element.GetProperty("id").GetString() ?? throw new FormatException("A Notion object has no id.");

    private static bool Flag(JsonElement element, string name) =>
        element.TryGetProperty(name, out var flag) && flag.ValueKind == JsonValueKind.True;

    private static void Expect(JsonElement element, string property, string value)
    {
        if (element.GetProperty(property).GetString() != value)
        {
            throw new InvalidOperationException($"Expected a Notion {value}.");
        }
    }
}
