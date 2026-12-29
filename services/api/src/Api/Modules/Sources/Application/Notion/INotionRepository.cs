using Api.Modules.Sources.Domain;

namespace Api.Modules.Sources.Application.Notion;

/// <summary>Writes of a campaign's Notion connection, its runs and its exclusions (`03`, Notion).</summary>
public interface INotionRepository
{
    /// <summary>The campaign's connection, tracked, so that changes to it save with <see cref="QueueRunAsync"/>.</summary>
    Task<NotionConnection?> FindConnectionAsync(Guid campaignId, CancellationToken cancellationToken);

    void AddConnection(NotionConnection connection);

    /// <summary>Whether a run of the campaign is queued, reading or applying.</summary>
    Task<bool> HasActiveRunAsync(Guid campaignId, CancellationToken cancellationToken);

    /// <summary>Whether the campaign has a non-removed <c>notion</c> source.</summary>
    Task<bool> HasNotionSourcesAsync(Guid campaignId, CancellationToken cancellationToken);

    /// <summary>
    /// In one transaction, saves the tracked connection changes, deletes the campaign's finished runs, since only the
    /// latest run is kept, and inserts <paramref name="run"/>. False, with nothing saved, when another run of the campaign
    /// is queued, reading or applying, or when the stored root is no longer <paramref name="seenRootPageId"/>, the one the
    /// caller read (null for none), so a delayed request never syncs a root another request has replaced.
    /// </summary>
    Task<bool> QueueRunAsync(NotionSyncRun run, string? seenRootPageId, CancellationToken cancellationToken);

    /// <summary>
    /// Includes an excluded page again: its link loses the exclusion, the removed source and that source's edit flags, so the next sync imports the
    /// page as a new source, and keeps its container and parent, so the chain to the pages under it stays known.
    /// </summary>
    /// <returns>False when the campaign has no excluded link for the page.</returns>
    Task<bool> DeleteExclusionAsync(Guid campaignId, string notionPageId, CancellationToken cancellationToken);
}
