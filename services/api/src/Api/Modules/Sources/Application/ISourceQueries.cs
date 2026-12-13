using Api.Modules.Sources.Application.FindContentMatches;
using Api.Modules.Sources.Application.GetSourceText;
using Api.Modules.Sources.Application.ResolveCitedSource;
using Api.Modules.Sources.Application.SearchSources;

namespace Api.Modules.Sources.Application;

public interface ISourceQueries
{
    Task<IReadOnlyList<SourceDto>> ListAsync(Guid campaignId, CancellationToken cancellationToken);

    Task<SourceDto?> GetAsync(Guid campaignId, Guid sourceId, CancellationToken cancellationToken);

    /// <summary>Non-removed sources of the campaign whose published or pending version has one of the hashes.</summary>
    Task<IReadOnlyList<ContentMatchDto>> FindContentMatchesAsync(Guid campaignId, IReadOnlyList<string> hashes, CancellationToken cancellationToken);

    /// <summary>Chunks of the published versions of the campaign's non-removed sources that match the words, most relevant first.</summary>
    Task<IReadOnlyList<RetrievedChunk>> SearchAsync(Guid campaignId, string query, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// Chunks of the published versions of the campaign's non-removed sources nearest to the question's embedding, among
    /// embeddings of the given model only (`05`, Vector retrieval).
    /// </summary>
    Task<IReadOnlyList<RetrievedChunk>> SearchSemanticallyAsync(
        Guid campaignId, string model, ReadOnlyMemory<float> question, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// Chunks of the published versions of the campaign's non-removed sources with one of the session numbers, in session
    /// and chunk order (`05`, Fusion).
    /// </summary>
    Task<IReadOnlyList<RetrievedChunk>> ChunksOfSessionsAsync(
        Guid campaignId, IReadOnlyList<int> sessionNumbers, int limit, CancellationToken cancellationToken);

    /// <summary>The published text and chunk locators of a non-removed source, or null when nothing is published.</summary>
    Task<PublishedSourceText?> GetPublishedTextAsync(Guid campaignId, Guid sourceId, CancellationToken cancellationToken);

    /// <summary>The published version's id and chunk locators, without its text, of a non-removed source; null when nothing is published.</summary>
    Task<PublishedChunks?> GetPublishedChunksAsync(Guid campaignId, Guid sourceId, CancellationToken cancellationToken);
}
