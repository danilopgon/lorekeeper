using System.Globalization;
using System.Text.RegularExpressions;
using Api.SharedKernel;

namespace Api.Modules.Sources.Domain;

/// <summary>A source's optional position in the campaign's play order (`03`); two sources may share one.</summary>
public static partial class SessionNumber
{
    public const int Max = 9999;
    public const string InvalidCode = "source_session_number_invalid";

    public static Result<int?> Parse(int? value) =>
        value is null or (>= 0 and <= Max)
            ? Result<int?>.Success(value)
            : Error.Validation(InvalidCode, "Source session number must be between 0 and 9999.");

    /// <summary>Frontmatter <c>session: N</c> first, then the first <c>sesión N</c> in the title; null when neither gives one.</summary>
    public static int? Propose(string title, string? frontmatter)
    {
        var match = frontmatter is null ? Match.Empty : FrontmatterSession().Match(frontmatter);
        if (!match.Success)
        {
            match = TitleSession().Match(title);
        }

        return match.Success ? int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>The session numbers a question names, such as "¿qué pasó en la sesión 3?" (US-04.11), in order and without repeats.</summary>
    public static IReadOnlyList<int> Mentioned(string text) =>
        [.. TitleSession().Matches(text)
            .Select(match => int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture))
            .Distinct()];

    [GeneratedRegex(@"^session:[ \t]*(?<number>[0-9]{1,4})[ \t]*\r?$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex FrontmatterSession();

    [GeneratedRegex(@"(?<!\p{L})sesi[oó]n[ \t]*(?<number>[0-9]{1,4})(?![0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TitleSession();
}
