using Api.Modules.Sources.Application.SearchSources;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.Sources.Application.PublishedSources;

/// <summary>A non-removed source's published version with the metadata the source has now.</summary>
/// <param name="Bytes">The published text's size in UTF-8.</param>
/// <param name="ProposesAutomatically">
/// False for the first version of a <c>notion</c> source, which a sync created: State never runs it on its own (`03`).
/// </param>
public sealed record PublishedSource(
    Guid CampaignId,
    Guid SourceId,
    Guid VersionId,
    DateTimeOffset PublishedAt,
    KnowledgeStatusDto KnowledgeStatus,
    int? SessionNumber,
    int Bytes,
    bool ProposesAutomatically);

public sealed class GetPublishedSourceHandler(ISourceQueries sources) : IRequestHandler<GetPublishedSourceQuery, Result<PublishedSource?>>
{
    public async Task<Result<PublishedSource?>> Handle(GetPublishedSourceQuery query, CancellationToken cancellationToken) =>
        Result<PublishedSource?>.Success(await sources.GetPublishedSourceAsync(query.CampaignId, query.SourceId, cancellationToken));
}

/// <summary>Null when the source is removed or has published nothing.</summary>
public sealed record GetPublishedSourceQuery(Guid CampaignId, Guid SourceId) : IRequest<Result<PublishedSource?>>;

public sealed class ListPublishedSourcesHandler(ISourceQueries sources)
    : IRequestHandler<ListPublishedSourcesQuery, Result<IReadOnlyList<PublishedSource>>>
{
    public async Task<Result<IReadOnlyList<PublishedSource>>> Handle(ListPublishedSourcesQuery query, CancellationToken cancellationToken) =>
        Result<IReadOnlyList<PublishedSource>>.Success(await sources.ListPublishedSourcesAsync(query.PublishedAfter, cancellationToken));
}

/// <summary>Spans every campaign: only background work that then acts on one campaign at a time uses it, never a request.</summary>
public sealed record ListPublishedSourcesQuery(DateTimeOffset PublishedAfter) : IRequest<Result<IReadOnlyList<PublishedSource>>>;

public sealed class ListCampaignPublishedSourcesHandler(ISourceQueries sources)
    : IRequestHandler<ListCampaignPublishedSourcesQuery, Result<IReadOnlyList<PublishedSource>>>
{
    public async Task<Result<IReadOnlyList<PublishedSource>>> Handle(ListCampaignPublishedSourcesQuery query, CancellationToken cancellationToken) =>
        Result<IReadOnlyList<PublishedSource>>.Success(await sources.ListCampaignPublishedSourcesAsync(query.CampaignId, cancellationToken));
}

/// <summary>The campaign's non-removed sources that have a published version.</summary>
public sealed record ListCampaignPublishedSourcesQuery(Guid CampaignId) : IRequest<Result<IReadOnlyList<PublishedSource>>>;

public sealed class GetPublishedFragmentsHandler(ISourceQueries sources)
    : IRequestHandler<GetPublishedFragmentsQuery, Result<IReadOnlyList<RetrievedChunk>>>
{
    public async Task<Result<IReadOnlyList<RetrievedChunk>>> Handle(GetPublishedFragmentsQuery query, CancellationToken cancellationToken) =>
        Result<IReadOnlyList<RetrievedChunk>>.Success(await sources.GetPublishedFragmentsAsync(query.CampaignId, query.SourceId, cancellationToken));
}

/// <summary>The whole published version as chunks, read in one statement so they all belong to one version.</summary>
public sealed record GetPublishedFragmentsQuery(Guid CampaignId, Guid SourceId) : IRequest<Result<IReadOnlyList<RetrievedChunk>>>;
