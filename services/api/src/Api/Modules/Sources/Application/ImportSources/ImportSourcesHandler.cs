using Api.Modules.Sources.Application.SourceEvents;
using System.Text.Json.Serialization;
using Api.Modules.Sources.Domain;
using Api.Modules.Sources.Domain.Chunking;
using Api.SharedKernel;
using FluentValidation;
using MediatR;

namespace Api.Modules.Sources.Application.ImportSources;

public sealed class ImportSourcesHandler(
    IValidator<ImportSourcesCommand> validator,
    SourceLookup lookup,
    ISourceRepository sources,
    ISourceQueries sourceQueries,
    ISourceEvents events,
    TimeProvider timeProvider) : IRequestHandler<ImportSourcesCommand, Result<ImportSourcesResultDto>>
{
    public async Task<Result<ImportSourcesResultDto>> Handle(ImportSourcesCommand command, CancellationToken cancellationToken)
    {
        var campaignId = await lookup.FindCampaignAsync(command.CampaignId, cancellationToken);
        if (!campaignId.IsSuccess)
        {
            return campaignId.Error!;
        }

        if (await validator.ShapeErrorAsync(command, cancellationToken) is { } shapeError)
        {
            return shapeError;
        }

        var now = timeProvider.GetUtcNow();
        var outcomes = command.Files
            .Select((file, index) => (file, index, outcome: Accept(campaignId.Value, file, command.Metadata![index], now)))
            .ToList();

        foreach (var (_, _, outcome) in outcomes.Where(item => item.outcome.IsSuccess))
        {
            sources.Add(outcome.Value.Source, outcome.Value.Version, outcome.Value.Job);
        }

        await sources.SaveChangesAsync(cancellationToken);
        foreach (var (_, _, outcome) in outcomes.Where(item => item.outcome.IsSuccess))
        {
            events.Changed(new SourceKey(outcome.Value.Source.CampaignId, outcome.Value.Source.Id));
        }

        var items = new List<ImportItemDto>(outcomes.Count);
        foreach (var (file, index, outcome) in outcomes)
        {
            items.Add(outcome.IsSuccess
                ? ImportItemDto.Accepted(index, file.FileName, await ReadBackAsync(outcome.Value.Source, cancellationToken))
                : ImportItemDto.Rejected(index, file.FileName, outcome.Error!.Code));
        }

        return new ImportSourcesResultDto(items);
    }

    /// <summary>Checks one file in the documented order: name, type, size, encoding, emptiness, then metadata.</summary>
    private static Result<AcceptedSource> Accept(Guid campaignId, UploadedFile file, ImportMetadataEntry metadata, DateTimeOffset now)
    {
        var upload = SourceUpload.Read(file.FileName, file.Length, file.Content);
        if (!upload.IsSuccess)
        {
            return upload.Error!;
        }

        var parsed = SourceMetadata.Parse(
            metadata.Title,
            metadata.Category,
            metadata.KnowledgeStatus,
            metadata.SessionNumber,
            upload.Value.Format == SourceFormat.Markdown ? MarkdownSyntax.Frontmatter(upload.Value.Text.Value) : null);
        if (!parsed.IsSuccess)
        {
            return parsed.Error!;
        }

        var source = Source.Create(campaignId, parsed.Value, SourceOrigin.File, now);
        var version = SourceVersion.FromFile(source, upload.Value, now);
        return new AcceptedSource(source, version, SourceIngestionJob.Create(version, now));
    }

    /// <summary>Null when the source was removed between the save and this read; the item stays accepted (`06`).</summary>
    private Task<SourceDto?> ReadBackAsync(Source source, CancellationToken cancellationToken) =>
        sourceQueries.GetAsync(source.CampaignId, source.Id, cancellationToken);

    private sealed record AcceptedSource(Source Source, SourceVersion Version, SourceIngestionJob Job);
}

public sealed record ImportMetadataEntry(string? Title, string? Category, string? KnowledgeStatus, int? SessionNumber = null);

/// <summary><see cref="Metadata"/> is null when the metadata part is missing or is not a JSON array of entries.</summary>
public sealed record ImportSourcesCommand(string CampaignId, IReadOnlyList<UploadedFile> Files, IReadOnlyList<ImportMetadataEntry>? Metadata)
    : IRequest<Result<ImportSourcesResultDto>>;

public sealed record ImportSourcesResultDto(IReadOnlyList<ImportItemDto> Items);

public sealed record ImportItemDto(int Index, string FileName, ImportOutcomeDto Outcome, SourceDto? Source, string? ErrorCode)
{
    public static ImportItemDto Accepted(int index, string fileName, SourceDto? source) => new(index, fileName, ImportOutcomeDto.Accepted, source, null);

    public static ImportItemDto Rejected(int index, string fileName, string errorCode) => new(index, fileName, ImportOutcomeDto.Rejected, null, errorCode);
}

[JsonConverter(typeof(JsonStringEnumConverter<ImportOutcomeDto>))]
public enum ImportOutcomeDto
{
    [JsonStringEnumMemberName("accepted")] Accepted,
    [JsonStringEnumMemberName("rejected")] Rejected
}
