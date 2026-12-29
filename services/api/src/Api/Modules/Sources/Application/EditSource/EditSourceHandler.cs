using Api.Modules.Sources.Application.SourceEvents;
using Api.Modules.Sources.Domain;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.Sources.Application.EditSource;

public sealed class EditSourceHandler(
    SourceLookup lookup,
    ISourceRepository sources,
    ISourceQueries sourceQueries,
    ISourceEvents events,
    TimeProvider timeProvider) : IRequestHandler<EditSourceCommand, Result<SourceDto>>
{
    public async Task<Result<SourceDto>> Handle(EditSourceCommand command, CancellationToken cancellationToken)
    {
        var key = await lookup.FindSourceKeyAsync(command.CampaignId, command.SourceId, cancellationToken);
        if (!key.IsSuccess)
        {
            return key.Error!;
        }

        var title = command.Title is { } titleEdit ? SourceTitle.Create(titleEdit.Value) : null;
        var category = command.Category is { } categoryEdit ? SourceClassification.ParseCategory(categoryEdit.Value) : null;
        var knowledgeStatus = command.KnowledgeStatus is { } statusEdit ? ParseRequiredKnowledgeStatus(statusEdit.Value) : null;
        var sessionNumber = command.SessionNumber is { } sessionEdit ? SessionNumber.Parse(sessionEdit.Value) : null;

        IReadOnlyList<FieldError> errors =
        [
            .. title?.FieldErrors("title") ?? [],
            .. category?.FieldErrors("category") ?? [],
            .. knowledgeStatus?.FieldErrors("knowledgeStatus") ?? [],
            .. sessionNumber?.FieldErrors("sessionNumber") ?? []
        ];
        if (errors.Count > 0)
        {
            return Error.InvalidFields("Source metadata is invalid.", errors);
        }

        var locked = await sources.LockExistingAsync(key.Value, cancellationToken);
        if (!locked.IsSuccess)
        {
            return locked.Error!;
        }

        var source = locked.Value.Source;
        var edited = new SourceMetadata(
            title?.Value ?? source.Title,
            category is null ? source.Category : category.Value,
            knowledgeStatus?.Value ?? source.KnowledgeStatus,
            sessionNumber is null ? source.SessionNumber : sessionNumber.Value);

        var titleChanged = edited.Title != source.Title;
        var statusChanged = edited.KnowledgeStatus != source.KnowledgeStatus;
        var sessionChanged = edited.SessionNumber != source.SessionNumber;
        if (source.Origin == SourceOrigin.Notion && (titleChanged || statusChanged || sessionChanged)
            && await sources.FindNotionPageAsync(source, cancellationToken) is { } page)
        {
            // From now on the sync leaves these fields as the operator set them (`03`, NotionPage).
            page.MarkEdited(titleChanged, statusChanged, sessionChanged);
        }

        if (source.Edit(edited, timeProvider.GetUtcNow()))
        {
            await sources.SaveChangesAsync(cancellationToken);
            events.Changed(key.Value);
        }
        else
        {
            await sources.ReleaseAsync(cancellationToken);
        }

        return await sourceQueries.ReadBackAsync(key.Value, cancellationToken);
    }

    /// <summary>Unlike a new source, where an absent status means `unknown`, an explicit null in an edit is invalid (`06`).</summary>
    private static Result<KnowledgeStatus> ParseRequiredKnowledgeStatus(string? value) =>
        value is null
            ? Error.Validation(SourceClassification.KnowledgeStatusInvalidCode, "Source knowledge status is invalid.")
            : SourceClassification.ParseKnowledgeStatus(value);
}

/// <summary>A field the request contains, possibly with a null value; an absent field is a null <see cref="FieldEdit"/>.</summary>
public sealed record FieldEdit<T>(T Value);

public sealed record EditSourceCommand(
    string CampaignId,
    string SourceId,
    FieldEdit<string?>? Title,
    FieldEdit<string?>? Category,
    FieldEdit<string?>? KnowledgeStatus,
    FieldEdit<int?>? SessionNumber) : IRequest<Result<SourceDto>>;
