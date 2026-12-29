using Api.SharedKernel;

namespace Api.Modules.Sources.Application.Notion;

/// <summary>Public failures of a sync run (`06`, <c>NotionSyncRunDto.errorCode</c>).</summary>
public static class NotionSyncErrors
{
    public static readonly Error RootNotAccessible = Error.Conflict(
        "notion_root_not_accessible", "The Notion root does not exist, is in the trash or is not shared with the integration.");

    public static readonly Error RootTooLarge = Error.Conflict(
        "notion_root_too_large", "The Notion root has more pages than a campaign may import.");

    /// <summary>How a failure to read the root is told, by a sync and by <c>PUT /notion/root</c> alike.</summary>
    public static Error ForRoot(Error readError) =>
        readError == NotionErrors.NotAccessible || readError == NotionErrors.Rejected ? RootNotAccessible : readError;
}

public static class NotionWarningKinds
{
    public const string Unreadable = "unreadable";
    public const string DatabaseUnreadable = "database_unreadable";
    public const string SyncedBlockUnreadable = "synced_block_unreadable";
    public const string UnsupportedBlocks = "unsupported_blocks";
    public const string TooLarge = "too_large";
    public const string BecameEmpty = "became_empty";
    public const string SourceProcessing = "source_processing";
}

/// <param name="ContainerId">The page or database whose listing contained it.</param>
/// <param name="ParentPageId">The page whose blocks hold it or its database, so the chain of containers stays known (`03`).</param>
/// <param name="Blocks">Null when its blocks could not be read: its source is kept as it is (`03`).</param>
/// <param name="Warnings">Kinds from <see cref="NotionWarningKinds"/> found while reading, in the order found.</param>
public sealed record NotionReadPage(
    string Id,
    string ContainerId,
    string ParentPageId,
    string Title,
    IReadOnlyList<NotionProperty> Properties,
    IReadOnlyList<NotionBlock>? Blocks,
    IReadOnlyList<string> Warnings);

/// <param name="PagesRead">How many pages were handed to the caller; the root itself is not one (US-06).</param>
/// <param name="UnreadableContainers">Pages and databases that could not be listed: what was under them is not gone.</param>
/// <param name="Incomplete">Notion was unavailable somewhere, so the run must remove nothing.</param>
/// <param name="RootWarnings">Warnings about the root's own blocks, such as a database it shows that Notion does not return.</param>
public sealed record NotionTree(
    string RootTitle,
    int PagesRead,
    IReadOnlySet<string> UnreadableContainers,
    bool Incomplete,
    IReadOnlyList<string> RootWarnings);

public sealed record NotionReadProgress(int PagesFound, int PagesRead);

/// <summary>
/// Reads every page under a root by the rules in `03` (Notion, Reading the tree): child pages anywhere in a page's
/// blocks and the rows of its databases, not linked or mentioned pages. Each page is handed to the caller as soon as it
/// is read, with its warnings complete, and then dropped, so a large root is never held in memory whole. Nothing is
/// applied here; a run applies the tree once it is read whole (`03`).
/// </summary>
public sealed class NotionTreeReader(INotionReader notion)
{
    public async Task<Result<NotionTree>> ReadAsync(
        string rootPageId,
        int maxPages,
        Func<NotionReadPage, NotionReadProgress, CancellationToken, Task> onPage,
        CancellationToken cancellationToken)
    {
        var root = await notion.GetPageAsync(rootPageId, cancellationToken);
        if (!root.IsSuccess)
        {
            return NotionSyncErrors.ForRoot(root.Error!);
        }

        if (root.Value.InTrash)
        {
            return NotionSyncErrors.RootNotAccessible;
        }

        var walk = new Walk(maxPages);
        var rootBlocks = await notion.GetBlocksAsync(rootPageId, cancellationToken);
        if (!rootBlocks.IsSuccess)
        {
            return NotionSyncErrors.ForRoot(rootBlocks.Error!);
        }

        if (await DiscoverAsync(rootPageId, rootBlocks.Value, walk, cancellationToken) is { } rootFailure)
        {
            return rootFailure;
        }

        while (walk.Queue.TryDequeue(out var found))
        {
            var blocks = await notion.GetBlocksAsync(found.Id, cancellationToken);
            IReadOnlyList<NotionBlock>? read = null;
            if (blocks.IsSuccess)
            {
                read = blocks.Value;
                if (await DiscoverAsync(found.Id, read, walk, cancellationToken) is { } failure)
                {
                    return failure;
                }
            }
            else if (Fatal(blocks.Error!))
            {
                return blocks.Error!;
            }
            else
            {
                walk.Unreadable(found.Id, blocks.Error!);
                walk.Warn(found.Id, NotionWarningKinds.Unreadable);
            }

            walk.PagesRead++;
            await onPage(found with { Blocks = read, Warnings = walk.WarningsOf(found.Id) }, new NotionReadProgress(walk.Found, walk.PagesRead), cancellationToken);
        }

        return new NotionTree(root.Value.Title, walk.PagesRead, walk.UnreadableContainers, walk.Incomplete, walk.WarningsOf(rootPageId));
    }

    /// <summary>Queues the child pages and database rows found in a page's blocks; an error only when the run must fail.</summary>
    private async Task<Error?> DiscoverAsync(string pageId, IReadOnlyList<NotionBlock> blocks, Walk walk, CancellationToken cancellationToken)
    {
        foreach (var block in Descendants(blocks))
        {
            if (block.Type == "child_page")
            {
                if (!walk.Enqueue(new NotionReadPage(block.Id, pageId, pageId, block.ChildTitle ?? "", [], null, [])))
                {
                    return NotionSyncErrors.RootTooLarge;
                }
            }
            else if (block.Type == "child_database" && await ReadDatabaseAsync(pageId, block.Id, walk, cancellationToken) is { } failure)
            {
                return failure;
            }
        }

        return null;
    }

    private async Task<Error?> ReadDatabaseAsync(string pageId, string databaseId, Walk walk, CancellationToken cancellationToken)
    {
        var dataSources = await notion.GetDataSourcesAsync(databaseId, cancellationToken);
        if (!dataSources.IsSuccess)
        {
            if (Fatal(dataSources.Error!))
            {
                return dataSources.Error!;
            }

            // Notion does not serve linked views, so they land here too; they never block removal elsewhere (`03`).
            walk.Unreadable(databaseId, dataSources.Error!);
            if (dataSources.Error != NotionErrors.Unavailable)
            {
                walk.Warn(pageId, NotionWarningKinds.DatabaseUnreadable);
            }

            return null;
        }

        if (dataSources.Value.Count == 0)
        {
            // A linked view, or a database no longer shared: Notion returns both without data sources (`06`).
            // Its rows, if any were imported, are kept like those of any database skipped as unreadable (`03`).
            walk.Unreadable(databaseId, NotionErrors.NotAccessible);
            walk.Warn(pageId, NotionWarningKinds.DatabaseUnreadable);
        }

        foreach (var dataSourceId in dataSources.Value)
        {
            var rows = await notion.QueryDataSourceAsync(dataSourceId, cancellationToken);
            if (!rows.IsSuccess)
            {
                if (Fatal(rows.Error!))
                {
                    return rows.Error!;
                }

                walk.Unreadable(databaseId, rows.Error!);
                if (rows.Error != NotionErrors.Unavailable)
                {
                    walk.Warn(pageId, NotionWarningKinds.DatabaseUnreadable);
                }

                continue;
            }

            foreach (var row in rows.Value.Where(row => !row.InTrash))
            {
                if (!walk.Enqueue(new NotionReadPage(row.Id, databaseId, pageId, row.Title, row.Properties, null, [])))
                {
                    return NotionSyncErrors.RootTooLarge;
                }
            }
        }

        return null;
    }

    /// <summary>Blocks at every depth of a page, but not inside its subpages or databases, which are read on their own.</summary>
    private static IEnumerable<NotionBlock> Descendants(IReadOnlyList<NotionBlock> blocks)
    {
        foreach (var block in blocks)
        {
            yield return block;
            foreach (var child in Descendants(block.Children))
            {
                yield return child;
            }
        }
    }

    private static bool Fatal(Error error) => error == NotionErrors.Unauthorized || error == NotionErrors.Failed || error == NotionErrors.NotConfigured;

    private sealed class Walk(int maxPages)
    {
        private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> _warnings = new(StringComparer.Ordinal);
        private readonly HashSet<string> _unreadable = new(StringComparer.Ordinal);

        public Queue<NotionReadPage> Queue { get; } = new();

        public int PagesRead { get; set; }

        public int Found => _seen.Count;

        public bool Incomplete { get; private set; }

        public IReadOnlySet<string> UnreadableContainers => _unreadable;

        /// <summary>False once the root holds more pages than allowed.</summary>
        public bool Enqueue(NotionReadPage page)
        {
            if (!_seen.Add(page.Id))
            {
                return true;
            }

            if (_seen.Count > maxPages)
            {
                return false;
            }

            Queue.Enqueue(page);
            return true;
        }

        public void Unreadable(string containerId, Error error)
        {
            _unreadable.Add(containerId);
            Incomplete |= error == NotionErrors.Unavailable;
        }

        public void Warn(string pageId, string kind)
        {
            if (!_warnings.TryGetValue(pageId, out var kinds))
            {
                _warnings[pageId] = kinds = [];
            }

            if (!kinds.Contains(kind))
            {
                kinds.Add(kind);
            }
        }

        public IReadOnlyList<string> WarningsOf(string pageId) => _warnings.TryGetValue(pageId, out var kinds) ? [.. kinds] : [];
    }
}
