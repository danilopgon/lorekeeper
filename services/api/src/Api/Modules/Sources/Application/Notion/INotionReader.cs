using System.Text.Json.Serialization;
using Api.SharedKernel;

namespace Api.Modules.Sources.Application.Notion;

/// <summary>
/// Reads a Notion workspace through the installation's internal integration (`06`, External integrations). The
/// adapter parses Notion's responses into these types, so nothing from Notion's wire format reaches Sources.
/// Every failure is one of <see cref="NotionErrors"/>.
/// </summary>
public interface INotionReader
{
    /// <summary>A page with its title and properties; <see cref="NotionErrors.NotAPage"/> when the id is a database.</summary>
    Task<Result<NotionPage>> GetPageAsync(string pageId, CancellationToken cancellationToken);

    /// <summary>
    /// The page's block tree, every level read, except inside <c>child_page</c> and <c>child_database</c> blocks. A
    /// synced copy whose original the integration cannot read is returned with <see cref="NotionBlock.Unreadable"/>.
    /// </summary>
    Task<Result<IReadOnlyList<NotionBlock>>> GetBlocksAsync(string pageId, CancellationToken cancellationToken);

    /// <summary>The data sources of the database a <c>child_database</c> block shows.</summary>
    Task<Result<IReadOnlyList<string>>> GetDataSourcesAsync(string databaseId, CancellationToken cancellationToken);

    /// <summary>Every non-trashed row of a data source, with its properties read whole.</summary>
    Task<Result<IReadOnlyList<NotionPage>>> QueryDataSourceAsync(string dataSourceId, CancellationToken cancellationToken);
}

/// <summary>Failures of <see cref="INotionReader"/>. Their codes are internal until a sync maps them (`06`).</summary>
public static class NotionErrors
{
    public static readonly Error NotConfigured =
        Error.Unavailable("notion_not_configured", "This installation has no Notion integration token.");

    /// <summary>Notion refused the token (<c>401</c>).</summary>
    public static readonly Error Unauthorized =
        Error.Unavailable("notion_unauthorized", "Notion refused the integration token.");

    /// <summary>A <c>429</c>, a <c>5xx</c>, a timeout or a network failure after the configured retries.</summary>
    public static readonly Error Unavailable =
        Error.Unavailable("notion_unavailable", "Notion did not respond. Try again later.");

    /// <summary>A <c>403</c> or <c>404</c>: the object does not exist, is trashed or is not shared with the integration.</summary>
    public static readonly Error NotAccessible =
        Error.NotFound("notion_not_accessible", "Notion does not share this object with the integration.");

    /// <summary>A <c>400</c>; Notion answers it for a linked database view, among others.</summary>
    public static readonly Error Rejected =
        Error.Conflict("notion_rejected", "Notion rejected the request.");

    public static readonly Error NotAPage =
        Error.Conflict("notion_root_not_page", "The Notion object is a database, not a page.");

    /// <summary>Any other <c>4xx</c>, or a response that does not parse.</summary>
    public static readonly Error Failed =
        Error.Unavailable("notion_sync_failed", "Notion returned an unexpected response.");
}

/// <param name="Properties">Database row properties in Notion's order; empty for a plain page.</param>
public sealed record NotionPage(string Id, string Title, bool InTrash, IReadOnlyList<NotionProperty> Properties);

public sealed record NotionProperty(string Name, NotionPropertyValue Value);

/// <summary>
/// A property's value as Lorekeeper reads it (`03`, Rendering); every other type is <see cref="NotionIgnoredValue"/>.
/// A sync stages it as JSON until every related title is known, so each kind has a fixed discriminator.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(NotionTextValue), "text")]
[JsonDerivedType(typeof(NotionChoiceValue), "choice")]
[JsonDerivedType(typeof(NotionChoicesValue), "choices")]
[JsonDerivedType(typeof(NotionNumberValue), "number")]
[JsonDerivedType(typeof(NotionDateValue), "date")]
[JsonDerivedType(typeof(NotionCheckboxValue), "checkbox")]
[JsonDerivedType(typeof(NotionPlainValue), "plain")]
[JsonDerivedType(typeof(NotionRelationValue), "relation")]
[JsonDerivedType(typeof(NotionIgnoredValue), "ignored")]
public abstract record NotionPropertyValue;

/// <summary>A text or title property.</summary>
public sealed record NotionTextValue(IReadOnlyList<NotionText> Text) : NotionPropertyValue;

/// <summary>A select or status, or null when empty.</summary>
public sealed record NotionChoiceValue(string? Name) : NotionPropertyValue;

public sealed record NotionChoicesValue(IReadOnlyList<string> Names) : NotionPropertyValue;

public sealed record NotionNumberValue(decimal? Number) : NotionPropertyValue;

/// <summary>Notion's ISO dates, as given.</summary>
public sealed record NotionDateValue(string? Start, string? End) : NotionPropertyValue;

public sealed record NotionCheckboxValue(bool Checked) : NotionPropertyValue;

/// <summary>A URL, email or phone number.</summary>
public sealed record NotionPlainValue(string? Value) : NotionPropertyValue;

public sealed record NotionRelationValue(IReadOnlyList<string> PageIds) : NotionPropertyValue;

/// <summary>Formulas, rollups, people, files and the created, edited and unique-id properties.</summary>
public sealed record NotionIgnoredValue(string Type) : NotionPropertyValue;

public enum NotionTextKind
{
    Text,
    PageMention,
    DateMention,
    PersonMention,
    OtherMention,
    Equation
}

/// <summary>A run of inline text; <see cref="PlainText"/> is Notion's rendering of it (a page mention's title, a date).</summary>
public sealed record NotionText(string PlainText, NotionTextKind Kind = NotionTextKind.Text, bool Bold = false, bool Italic = false, bool Code = false);

/// <param name="Type">Notion's block type, such as <c>paragraph</c> or <c>heading_2</c>.</param>
/// <param name="Text">The block's own text: a paragraph's, a heading's, a code block's or a toggle's title.</param>
/// <param name="Cells">A <c>table_row</c>'s cells.</param>
/// <param name="ChildTitle">The title of a <c>child_page</c> or <c>child_database</c>.</param>
/// <param name="Unreadable">A synced copy whose original the integration cannot read; it has no children.</param>
public sealed record NotionBlock(
    string Id,
    string Type,
    IReadOnlyList<NotionText> Text,
    IReadOnlyList<NotionBlock> Children,
    IReadOnlyList<NotionText>? Caption = null,
    bool Checked = false,
    bool HasColumnHeader = false,
    IReadOnlyList<IReadOnlyList<NotionText>>? Cells = null,
    string? ChildTitle = null,
    bool Unreadable = false);
