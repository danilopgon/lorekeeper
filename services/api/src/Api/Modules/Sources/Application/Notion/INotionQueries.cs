namespace Api.Modules.Sources.Application.Notion;

/// <summary>Reads of a campaign's Notion connection (`06`, Notion).</summary>
public interface INotionQueries
{
    Task<NotionOverview> GetAsync(Guid campaignId, CancellationToken cancellationToken);

    /// <summary>The campaign's latest run, or null before the first.</summary>
    Task<NotionSyncRunDto?> LastRunAsync(Guid campaignId, CancellationToken cancellationToken);
}

/// <param name="SourceCount">The campaign's non-removed <c>notion</c> sources.</param>
/// <param name="Excluded">The excluded pages, with the title of their source's tombstone, ordered by title.</param>
public sealed record NotionOverview(NotionRootDto? Root, int SourceCount, NotionSyncRunDto? LastRun, IReadOnlyList<NotionExclusionDto> Excluded);
