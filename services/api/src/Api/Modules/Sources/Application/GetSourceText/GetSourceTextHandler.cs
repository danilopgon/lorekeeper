using Api.Modules.Sources.Domain;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.Sources.Application.GetSourceText;

public sealed class GetSourceTextHandler(SourceLookup lookup, ISourceQueries sources)
    : IRequestHandler<GetSourceTextQuery, Result<SourceTextDto>>
{
    public static readonly Error Unpublished = Error.Conflict(
        "source_unpublished",
        "The source has no published version yet.");

    public async Task<Result<SourceTextDto>> Handle(GetSourceTextQuery query, CancellationToken cancellationToken)
    {
        var key = await lookup.FindSourceKeyAsync(query.CampaignId, query.SourceId, cancellationToken);
        if (!key.IsSuccess)
        {
            return key.Error!;
        }

        if (await sources.GetAsync(key.Value.CampaignId, key.Value.SourceId, cancellationToken) is not { } source)
        {
            return SourceIdParser.NotFound;
        }

        if (await sources.GetPublishedTextAsync(key.Value.CampaignId, key.Value.SourceId, cancellationToken) is { } text)
        {
            return new SourceTextDto(source, text.Text, text.Chunks);
        }

        // A removal that commits between the two reads is not found, not unpublished.
        return await sources.GetAsync(key.Value.CampaignId, key.Value.SourceId, cancellationToken) is null
            ? SourceIdParser.NotFound
            : Unpublished;
    }
}

public sealed record GetSourceTextQuery(string CampaignId, string SourceId) : IRequest<Result<SourceTextDto>>;

public sealed record SourceTextDto(SourceDto Source, string Text, IReadOnlyList<SourceTextChunkDto> Chunks);

public sealed record SourceTextChunkDto(string Id, IReadOnlyList<string> HeadingPath, int StartLine, int EndLine);

/// <summary>The published text of a source with its chunk locators, as read from persistence.</summary>
public sealed record PublishedSourceText(string Text, IReadOnlyList<SourceTextChunkDto> Chunks);
