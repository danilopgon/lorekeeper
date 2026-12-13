using Api.SharedKernel;
using MediatR;

namespace Api.Modules.Sources.Application.ResolveCitedSource;

/// <summary>Compares a citation's snapshot with its source as it is now (`03`, ChatCitation).</summary>
public sealed class ResolveCitedSourceHandler(ISourceQueries sources)
    : IRequestHandler<ResolveCitedSourceQuery, Result<CitedSource>>
{
    public async Task<Result<CitedSource>> Handle(ResolveCitedSourceQuery query, CancellationToken cancellationToken)
    {
        var published = await sources.GetPublishedChunksAsync(query.CampaignId, query.SourceId, cancellationToken);
        return CitedSourceResolution.Resolve(query, published);
    }
}

/// <summary>The snapshot a citation kept: the version and chunk it cited, and that chunk's heading path.</summary>
public sealed record ResolveCitedSourceQuery(
    Guid CampaignId, Guid SourceId, Guid SourceVersionId, Guid ChunkId, IReadOnlyList<string> HeadingPath)
    : IRequest<Result<CitedSource>>;

public enum CitedSourceState
{
    Available,
    Updated,
    Removed
}

/// <summary>The source's state and the chunk of its published version to link to, if any.</summary>
public sealed record CitedSource(CitedSourceState State, CitedChunk? Current);

public sealed record CitedChunk(Guid SourceId, Guid ChunkId, int StartLine, int EndLine);

/// <summary>The chunk locators of a non-removed source's published version, in chunk order.</summary>
public sealed record PublishedChunks(Guid SourceId, Guid VersionId, IReadOnlyList<PublishedChunk> Chunks);

public sealed record PublishedChunk(Guid Id, IReadOnlyList<string> HeadingPath, int StartLine, int EndLine);

public static class CitedSourceResolution
{
    /// <summary>
    /// Available while the cited version is still published, linking to the cited chunk. Updated once another version is
    /// published, linking to its first chunk with the same heading path, or to its start when none has it. Removed, with
    /// no link, when nothing is published any more. Heading paths match exactly: a renamed heading links to the start.
    /// </summary>
    public static CitedSource Resolve(ResolveCitedSourceQuery citation, PublishedChunks? published)
    {
        if (published is null)
        {
            return new CitedSource(CitedSourceState.Removed, null);
        }

        var state = published.VersionId == citation.SourceVersionId ? CitedSourceState.Available : CitedSourceState.Updated;
        var chunk = (state == CitedSourceState.Available ? published.Chunks.FirstOrDefault(candidate => candidate.Id == citation.ChunkId) : null)
            ?? published.Chunks.FirstOrDefault(candidate => candidate.HeadingPath.SequenceEqual(citation.HeadingPath, StringComparer.Ordinal))
            ?? published.Chunks.FirstOrDefault();

        return new CitedSource(
            state,
            chunk is null ? null : new CitedChunk(published.SourceId, chunk.Id, chunk.StartLine, chunk.EndLine));
    }
}
