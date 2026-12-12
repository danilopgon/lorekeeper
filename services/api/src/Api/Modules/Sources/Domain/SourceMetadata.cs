using Api.SharedKernel;

namespace Api.Modules.Sources.Domain;

/// <summary>The operator-editable fields of a source, validated together for paste, import and edit.</summary>
public sealed record SourceMetadata(SourceTitle Title, SourceCategory? Category, KnowledgeStatus KnowledgeStatus, int? SessionNumber)
{
    /// <summary>For a new source: an absent session number is proposed from the frontmatter or the title (`03`).</summary>
    public static Result<SourceMetadata> Parse(
        string? title,
        string? category,
        string? knowledgeStatus,
        int? sessionNumber,
        string? frontmatter)
    {
        var parsedTitle = SourceTitle.Create(title);
        var parsedCategory = SourceClassification.ParseCategory(category);
        var parsedStatus = SourceClassification.ParseKnowledgeStatus(knowledgeStatus);
        var parsedSession = Domain.SessionNumber.Parse(sessionNumber);

        IReadOnlyList<FieldError> errors =
        [
            .. parsedTitle.FieldErrors("title"),
            .. parsedCategory.FieldErrors("category"),
            .. parsedStatus.FieldErrors("knowledgeStatus"),
            .. parsedSession.FieldErrors("sessionNumber")
        ];

        if (errors.Count > 0)
        {
            return Error.InvalidFields("Source metadata is invalid.", errors);
        }

        return new SourceMetadata(
            parsedTitle.Value,
            parsedCategory.Value,
            parsedStatus.Value,
            parsedSession.Value ?? Domain.SessionNumber.Propose(parsedTitle.Value.Value, frontmatter));
    }
}
