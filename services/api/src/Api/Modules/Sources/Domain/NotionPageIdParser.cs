using System.Text.RegularExpressions;
using Api.SharedKernel;

namespace Api.Modules.Sources.Domain;

/// <summary>
/// Reads a Notion page id from a pasted link or id (`06`, <c>PUT /notion/root</c>): the <c>p</c> query parameter of a
/// peek link when there is one, otherwise the dashed UUID or 32 hexadecimal characters that end the link's last path
/// segment. Ids come out as Sources stores them: lowercase dashed UUIDs.
/// </summary>
public static partial class NotionPageIdParser
{
    public const string RootInvalidCode = "notion_root_invalid";
    public const string PageIdInvalidCode = "notion_page_id_invalid";

    public static Error RootInvalid { get; } = Error.Validation(RootInvalidCode, "The text holds no Notion page id.");

    /// <summary>A root given as a Notion link or id.</summary>
    public static Result<string> ParseLink(string? link)
    {
        if (string.IsNullOrWhiteSpace(link))
        {
            return RootInvalid;
        }

        var text = link.Trim();
        var queryStart = text.IndexOf('?', StringComparison.Ordinal);
        var fragmentStart = text.IndexOf('#', StringComparison.Ordinal);
        var pathEnd = new[] { queryStart, fragmentStart, text.Length }.Where(index => index >= 0).Min();
        if (queryStart >= 0 && queryStart == pathEnd)
        {
            var queryEnd = fragmentStart > queryStart ? fragmentStart : text.Length;
            var peek = QueryParameter(text[(queryStart + 1)..queryEnd], "p");
            if (peek is not null)
            {
                return Normalize(peek) is { } peekId ? peekId : RootInvalid;
            }
        }

        var path = text[..pathEnd].TrimEnd('/');
        var lastSegment = path[(path.LastIndexOf('/') + 1)..];
        var match = TrailingId().Match(lastSegment);
        return match.Success && Normalize(match.Value) is { } id ? id : RootInvalid;
    }

    /// <summary>An id as the API returns it, dashed or not.</summary>
    public static Result<string> ParseId(string? value) =>
        Normalize(value?.Trim() ?? "") is { } id ? id : Error.Validation(PageIdInvalidCode, "Notion page id is invalid.");

    /// <summary>The link that opens a page in Notion.</summary>
    public static string Url(string pageId) => $"https://www.notion.so/{pageId.Replace("-", "", StringComparison.Ordinal)}";

    private static string? QueryParameter(string query, string name)
    {
        foreach (var pair in query.Split('&'))
        {
            var separator = pair.IndexOf('=', StringComparison.Ordinal);
            var key = separator < 0 ? pair : pair[..separator];
            if (string.Equals(key, name, StringComparison.Ordinal))
            {
                return separator < 0 ? "" : Uri.UnescapeDataString(pair[(separator + 1)..]);
            }
        }

        return null;
    }

    private static string? Normalize(string value)
    {
        var hex = value.Replace("-", "", StringComparison.Ordinal);
        if (!Hex32().IsMatch(hex) || (value.Contains('-', StringComparison.Ordinal) && !DashedUuid().IsMatch(value)))
        {
            return null;
        }

        hex = hex.ToLowerInvariant();
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
    }

    [GeneratedRegex("(?<![0-9a-fA-F])(?:[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}|[0-9a-fA-F]{32})$")]
    private static partial Regex TrailingId();

    [GeneratedRegex("^[0-9a-fA-F]{32}$")]
    private static partial Regex Hex32();

    [GeneratedRegex("^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$")]
    private static partial Regex DashedUuid();
}
