using Api.Modules.Sources.Application.Notion;
using Api.Modules.Sources.Application.SourceEvents;
using Api.Modules.Sources.Domain;
using Api.SharedKernel;
using Microsoft.Extensions.Options;

namespace Api.Modules.Sources.Application.SyncNotion;

/// <summary>
/// The applying of a sync run (`03`, Applying a page): writes each staged page to Sources under the source lock, then
/// removes the sources of gone pages. Each page commits on its own with the run's counts, so a crash mid-way leaves
/// every page either applied or untouched, and the next attempt finds the applied ones through their links.
/// </summary>
public sealed class NotionSyncApplier(
    INotionSyncRepository runs,
    ISourceRepository sources,
    ISourceEvents events,
    INotionSyncEvents runEvents,
    IOptions<NotionSyncOptions> options,
    TimeProvider timeProvider)
{
    /// <returns>False when the run's claim was lost; nothing more was written.</returns>
    public async Task<bool> ApplyAsync(
        ClaimedNotionSyncRun run,
        NotionTree tree,
        IReadOnlyList<NotionSyncWarning> rootWarnings,
        CancellationToken cancellationToken)
    {
        var staged = await runs.StagedTitlesAsync(run, cancellationToken);
        var links = (await runs.LinksAsync(run.CampaignId, cancellationToken)).ToDictionary(link => link.NotionPageId, StringComparer.Ordinal);
        var stagedTitles = staged.ToDictionary(page => page.NotionPageId, page => page.NotionTitle, StringComparer.Ordinal);
        var progress = new Progress(rootWarnings);

        string? RelatedTitle(string pageId) =>
            stagedTitles.TryGetValue(pageId, out var title) ? title : links.GetValueOrDefault(pageId)?.NotionTitle;

        foreach (var entry in staged)
        {
            var page = await runs.StagedPageAsync(run, entry.Ordinal, cancellationToken);
            if (page is null || !await ApplyPageAsync(run, page, links.GetValueOrDefault(page.NotionPageId), RelatedTitle, progress, cancellationToken))
            {
                return false;
            }
        }

        var unread = links.Values.Where(link => !stagedTitles.ContainsKey(link.NotionPageId)).ToList();
        var kept = UnderUnreadableContainers(unread, tree.UnreadableContainers);
        foreach (var link in unread.Where(link => kept.Contains(link.NotionPageId) && link is { IsExcluded: false, SourceId: not null }))
        {
            progress.Warn(link.NotionPageId, link.NotionTitle, NotionWarningKinds.Unreadable);
        }

        if (!tree.Incomplete)
        {
            foreach (var gone in unread.Where(link => !kept.Contains(link.NotionPageId)))
            {
                if (!await RemoveAsync(run, gone, progress, cancellationToken))
                {
                    return false;
                }
            }
        }

        return await RecordAsync(run, progress, cancellationToken);
    }

    /// <summary>
    /// The unread pages that are not gone (`03`, Unreadable containers): those whose container or parent page could not
    /// be listed, and, by the same rule, those under them.
    /// </summary>
    private static HashSet<string> UnderUnreadableContainers(IReadOnlyList<NotionSourcePage> unread, IReadOnlySet<string> unreadable)
    {
        var kept = new HashSet<string>(StringComparer.Ordinal);
        bool Protected(string id) => unreadable.Contains(id) || kept.Contains(id);

        bool grew;
        do
        {
            grew = false;
            foreach (var link in unread)
            {
                if (!kept.Contains(link.NotionPageId) && (Protected(link.ContainerId) || Protected(link.ParentPageId)))
                {
                    kept.Add(link.NotionPageId);
                    grew = true;
                }
            }
        }
        while (grew);

        return kept;
    }

    private async Task<bool> ApplyPageAsync(
        ClaimedNotionSyncRun run,
        NotionStagedPage page,
        NotionSourcePage? link,
        Func<string, string?> relatedTitle,
        Progress progress,
        CancellationToken cancellationToken)
    {
        if (link is { IsExcluded: true })
        {
            progress.Excluded++;
            return await RecordCommittedAsync(run, progress, cancellationToken);
        }

        foreach (var kind in NotionStaging.Warnings(page))
        {
            progress.Warn(page.NotionPageId, page.NotionTitle, kind);
        }

        var unsupported = NotionStaging.Unsupported(page);
        if (unsupported.Count > 0)
        {
            progress.Warn(page.NotionPageId, page.NotionTitle, NotionWarningKinds.UnsupportedBlocks, unsupported);
        }

        if (page.Body is null)
        {
            // Its blocks could not be read: its source, if any, is kept as it is, with the `unreadable` warning staged.
            if (link is { SourceId: not null })
            {
                progress.Unchanged++;
            }

            return await SaveLinkOnlyAsync(run, page, link, progress, cancellationToken);
        }

        var properties = NotionStaging.Properties(page);
        var metadata = NotionSourceMetadata.From(new NotionPage(page.NotionPageId, page.NotionTitle, InTrash: false, properties));
        // PostgreSQL cannot store U+0000, which Notion text may hold; dropping it keeps the rendering deterministic.
        var text = SourceText.Create(NotionPageRenderer.Compose(properties, page.Body, relatedTitle).Replace("\0", "", StringComparison.Ordinal));
        return link is { SourceId: not null }
            ? await UpdateAsync(run, page, link, metadata, text, progress, cancellationToken)
            : await CreateAsync(run, page, link, metadata, text, progress, cancellationToken);
    }

    /// <summary>
    /// Keeps the link of a page that has no source, so the chain of containers stays known through it (`03`, NotionPage).
    /// </summary>
    private async Task<bool> SaveLinkOnlyAsync(
        ClaimedNotionSyncRun run, NotionStagedPage page, NotionSourcePage? link, Progress progress, CancellationToken cancellationToken)
    {
        await sources.BeginAsync(cancellationToken);
        var before = progress.Snapshot();
        if (!await RecordAsync(run, progress, cancellationToken))
        {
            await sources.ReleaseAsync(cancellationToken);
            return false;
        }

        await SaveLinkAsync(run, page, link, sourceId: null, cancellationToken);
        await SaveAsync(run, page, progress, before, cancellationToken);
        return true;
    }

    /// <summary>Writes where the run found the page on the link as it stands now, never on the run's early snapshot.</summary>
    private async Task SaveLinkAsync(
        ClaimedNotionSyncRun run, NotionStagedPage page, NotionSourcePage? snapshot, Guid? sourceId, CancellationToken cancellationToken)
    {
        var current = snapshot is null ? null : await runs.LinkAsync(run.CampaignId, page.NotionPageId, cancellationToken);
        if (current is null)
        {
            runs.AddLink(NotionSourcePage.Create(run.CampaignId, page.NotionPageId, sourceId, page.ContainerId, page.ParentPageId, page.NotionTitle));
            return;
        }

        current.Read(page.ContainerId, page.ParentPageId, page.NotionTitle);
        if (sourceId is { } created)
        {
            current.Attach(created);
        }
    }

    private async Task<bool> CreateAsync(
        ClaimedNotionSyncRun run,
        NotionStagedPage page,
        NotionSourcePage? link,
        NotionSourceMetadata metadata,
        Result<SourceText> text,
        Progress progress,
        CancellationToken cancellationToken)
    {
        if (!text.IsSuccess)
        {
            if (text.Error!.Code == SourceText.EmptyCode)
            {
                progress.Empty++;
            }
            else
            {
                progress.Warn(page.NotionPageId, page.NotionTitle, NotionWarningKinds.TooLarge);
            }

            return await SaveLinkOnlyAsync(run, page, link, progress, cancellationToken);
        }

        var now = timeProvider.GetUtcNow();
        var source = Source.Create(run.CampaignId, ToSourceMetadata(metadata, category: null), SourceOrigin.Notion, now);
        var version = SourceVersion.FromNotion(source, text.Value, now);

        await sources.BeginAsync(cancellationToken);
        var before = progress.Snapshot();
        progress.Created++;
        if (!await RecordAsync(run, progress, cancellationToken))
        {
            await sources.ReleaseAsync(cancellationToken);
            return false;
        }

        sources.Add(source, version, SourceIngestionJob.Create(version, now));
        await SaveLinkAsync(run, page, link, source.Id, cancellationToken);
        if (await SaveAsync(run, page, progress, before, cancellationToken))
        {
            events.Changed(new SourceKey(run.CampaignId, source.Id));
        }

        return true;
    }

    private async Task<bool> UpdateAsync(
        ClaimedNotionSyncRun run,
        NotionStagedPage page,
        NotionSourcePage link,
        NotionSourceMetadata metadata,
        Result<SourceText> text,
        Progress progress,
        CancellationToken cancellationToken)
    {
        var locked = await sources.LockAsync(run.CampaignId, link.SourceId!.Value, cancellationToken);
        if (locked is null)
        {
            // The operator removed the source while the run was applying; that removal excluded the page.
            progress.Excluded++;
            return await RecordAsync(run, progress, cancellationToken);
        }

        // Under the source lock, the link carries every edit the operator committed; the run's snapshot may not.
        link = await runs.LinkAsync(run.CampaignId, page.NotionPageId, cancellationToken) ?? link;

        var source = locked.Source;
        var now = timeProvider.GetUtcNow();
        var before = progress.Snapshot();
        var edited = source.Edit(
            new SourceMetadata(
                link.TitleEdited ? source.Title : ToSourceMetadata(metadata, source.Category).Title,
                source.Category,
                link.KnowledgeStatusEdited ? source.KnowledgeStatus : metadata.KnowledgeStatus,
                link.SessionNumberEdited ? source.SessionNumber : metadata.SessionNumber),
            now);

        var queued = false;
        var becameEmpty = false;
        if (!text.IsSuccess)
        {
            becameEmpty = text.Error!.Code == SourceText.EmptyCode;
            progress.Warn(page.NotionPageId, page.NotionTitle, becameEmpty ? NotionWarningKinds.BecameEmpty : NotionWarningKinds.TooLarge);
        }
        else if (text.Value.ContentHash == locked.PublishedContentHash)
        {
            // Back to the published text while another version waits: that version would publish over it.
            if (locked.Pending is { Job.IsActive: true } waiting && waiting.Version.ContentHash != text.Value.ContentHash)
            {
                progress.Warn(page.NotionPageId, page.NotionTitle, NotionWarningKinds.SourceProcessing);
            }
        }
        else
        {
            if (locked.Pending is { Job.IsActive: true } pending)
            {
                // The same text already waiting means an earlier attempt of this run queued it.
                if (pending.Version.ContentHash != text.Value.ContentHash)
                {
                    progress.Warn(page.NotionPageId, page.NotionTitle, NotionWarningKinds.SourceProcessing);
                }
            }
            else
            {
                if (locked.Pending is { } failed)
                {
                    sources.DeleteVersion(source.CampaignId, failed.Version.Id);
                }

                var version = SourceVersion.FromNotion(source, text.Value, now);
                source.ReceiveContentUpdate(now);
                sources.AddVersion(version, SourceIngestionJob.Create(version, now));
                queued = true;
            }
        }

        if (becameEmpty)
        {
            progress.Empty++;
        }
        else if (edited || queued)
        {
            progress.Updated++;
        }
        else
        {
            progress.Unchanged++;
        }

        if (!await RecordAsync(run, progress, cancellationToken))
        {
            await sources.ReleaseAsync(cancellationToken);
            return false;
        }

        link.Read(page.ContainerId, page.ParentPageId, page.NotionTitle);
        if (await SaveAsync(run, page, progress, before, cancellationToken) && (edited || queued))
        {
            events.Changed(new SourceKey(run.CampaignId, source.Id));
        }

        return true;
    }

    /// <summary>Removes a gone page's source through the normal removal and deletes its link (`03`, Removal).</summary>
    private async Task<bool> RemoveAsync(ClaimedNotionSyncRun run, NotionSourcePage link, Progress progress, CancellationToken cancellationToken)
    {
        var locked = link is { IsExcluded: false, SourceId: { } sourceId } ? await sources.LockAsync(run.CampaignId, sourceId, cancellationToken) : null;
        await sources.BeginAsync(cancellationToken);
        var before = progress.Snapshot();
        if (locked is not null)
        {
            locked.Source.Remove(timeProvider.GetUtcNow());
            sources.DeleteAllVersions(locked.Source);
            progress.Removed++;
        }

        if (!await RecordAsync(run, progress, cancellationToken))
        {
            await sources.ReleaseAsync(cancellationToken);
            return false;
        }

        if (await runs.LinkAsync(run.CampaignId, link.NotionPageId, cancellationToken) is { } current)
        {
            runs.DeleteLink(current);
        }

        if (await SaveAsync(run, link.NotionPageId, link.NotionTitle, progress, before, cancellationToken) && locked is not null)
        {
            events.Removed(new SourceKey(run.CampaignId, locked.Source.Id));
        }

        return true;
    }

    private Task<bool> SaveAsync(ClaimedNotionSyncRun run, NotionStagedPage page, Progress progress, Progress.Counts before, CancellationToken cancellationToken) =>
        SaveAsync(run, page.NotionPageId, page.NotionTitle, progress, before, cancellationToken);

    /// <summary>
    /// Commits one page and forgets what it tracked, so a run never holds the pages it applied. A save discarded by a
    /// concurrent change rolls the page back: its counts are undone and the next sync applies it.
    /// </summary>
    private async Task<bool> SaveAsync(
        ClaimedNotionSyncRun run, string pageId, string title, Progress progress, Progress.Counts before, CancellationToken cancellationToken)
    {
        var outcome = await sources.SaveChangesAsync(cancellationToken);
        await sources.ReleaseAsync(cancellationToken);
        if (outcome == SourceSaveOutcome.Saved)
        {
            runEvents.Changed(run.CampaignId);
            return true;
        }

        progress.Restore(before);
        progress.Warn(pageId, title, NotionWarningKinds.SourceProcessing);
        await RecordCommittedAsync(run, progress, cancellationToken);
        return false;
    }

    /// <summary>Records the counts outside any page's transaction, so they are committed and announced at once.</summary>
    private async Task<bool> RecordCommittedAsync(ClaimedNotionSyncRun run, Progress progress, CancellationToken cancellationToken)
    {
        var recorded = await RecordAsync(run, progress, cancellationToken);
        if (recorded)
        {
            runEvents.Changed(run.CampaignId);
        }

        return recorded;
    }

    private Task<bool> RecordAsync(ClaimedNotionSyncRun run, Progress progress, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        return runs.RecordAppliedAsync(run, progress.Summary(), now + options.Value.Sync.Lease, now, cancellationToken);
    }

    private static SourceMetadata ToSourceMetadata(NotionSourceMetadata metadata, SourceCategory? category) =>
        new(
            SourceTitle.Create(metadata.Title) is { IsSuccess: true } title ? title.Value : SourceTitle.Create(NotionSourceMetadata.Untitled).Value,
            category,
            metadata.KnowledgeStatus,
            metadata.SessionNumber);

    private sealed class Progress(IReadOnlyList<NotionSyncWarning> rootWarnings)
    {
        private readonly List<NotionSyncWarning> _warnings = [.. rootWarnings];

        public int Created { get; set; }
        public int Updated { get; set; }
        public int Unchanged { get; set; }
        public int Removed { get; set; }
        public int Excluded { get; set; }
        public int Empty { get; set; }

        public readonly record struct Counts(int Created, int Updated, int Unchanged, int Removed, int Excluded, int Empty, int Warnings);

        public Counts Snapshot() => new(Created, Updated, Unchanged, Removed, Excluded, Empty, _warnings.Count);

        public void Restore(Counts counts)
        {
            (Created, Updated, Unchanged, Removed, Excluded, Empty) =
                (counts.Created, counts.Updated, counts.Unchanged, counts.Removed, counts.Excluded, counts.Empty);
            _warnings.RemoveRange(counts.Warnings, _warnings.Count - counts.Warnings);
        }

        public void Warn(string pageId, string title, string kind, IReadOnlyDictionary<string, int>? detail = null) =>
            _warnings.Add(new NotionSyncWarning(pageId, title, kind, detail));

        public NotionApplySummary Summary() =>
            new(Created, Updated, Unchanged, Removed, Excluded, Empty, NotionStaging.SerializeWarnings(_warnings));
    }
}
