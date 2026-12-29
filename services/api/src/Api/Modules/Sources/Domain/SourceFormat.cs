using Api.SharedKernel;

namespace Api.Modules.Sources.Domain;

public enum SourceFormat
{
    Markdown,
    Text
}

public static class SourceFormats
{
    public const string UnsupportedCode = "source_file_type_unsupported";
    public const string FileNameInvalidCode = "source_file_name_invalid";

    /// <summary>Largest accepted upload: 1 MiB of text plus a 3-byte UTF-8 byte order mark.</summary>
    public const int MaxFileBytes = SourceText.MaxBytes + 3;

    public static Result<SourceFormat> FromFileName(string? fileName) =>
        Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant() switch
        {
            ".md" or ".markdown" => SourceFormat.Markdown,
            ".txt" => SourceFormat.Text,
            _ => Error.Validation(UnsupportedCode, "Only .md, .markdown and .txt files are supported.")
        };

    /// <summary>A client-supplied file name is stored as text, which in PostgreSQL cannot hold U+0000.</summary>
    public static bool IsStorableFileName(string fileName) => !fileName.Contains((char)0);

    /// <summary>
    /// Pasted text and .txt files are plain text; Markdown file names and Notion pages, which Lorekeeper renders as
    /// Markdown (`03`, Notion), enable heading-aware chunking.
    /// </summary>
    public static SourceFormat ForVersion(SourceVersion version, SourceOrigin origin)
    {
        if (origin == SourceOrigin.Notion)
        {
            return SourceFormat.Markdown;
        }

        var format = FromFileName(version.FileName);
        return format.IsSuccess ? format.Value : SourceFormat.Text;
    }
}
