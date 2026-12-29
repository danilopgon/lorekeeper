using System.Globalization;
using System.Text.Json;
using Api.Modules.Sources.Application.Notion;
using Api.Modules.Sources.Domain;
using Api.Modules.Sources.Infrastructure.Persistence;
using Api.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Sources.Infrastructure.Notion;

public sealed class NotionQueries(SourcesDbContext dbContext) : INotionQueries
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly StringComparer TitleOrder = StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase);

    public async Task<NotionOverview> GetAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        var connection = await dbContext.NotionConnections.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CampaignId == campaignId, cancellationToken);
        var sourceCount = await dbContext.Sources.AsNoTracking()
            .CountAsync(source => source.CampaignId == campaignId && source.Origin == SourceOrigin.Notion && source.RemovedAt == null, cancellationToken);
        var excluded = await dbContext.NotionPages.AsNoTracking()
            .Where(page => page.CampaignId == campaignId && page.ExcludedAt != null)
            .Select(page => new { page.NotionPageId, page.NotionTitle, page.SourceId })
            .ToListAsync(cancellationToken);
        var tombstoneIds = excluded.Where(page => page.SourceId is not null).Select(page => page.SourceId!.Value).ToList();
        var tombstones = await dbContext.Sources.AsNoTracking()
            .Where(source => source.CampaignId == campaignId && tombstoneIds.Contains(source.Id))
            .Select(source => new { source.Id, source.Title })
            .ToDictionaryAsync(source => source.Id, source => source.Title.Value, cancellationToken);

        var root = connection is null
            ? null
            : new NotionRootDto(connection.RootPageId, connection.RootTitle, NotionPageIdParser.Url(connection.RootPageId));
        var exclusions = excluded
            .Select(page => new NotionExclusionDto(
                page.NotionPageId,
                page.SourceId is { } sourceId && tombstones.TryGetValue(sourceId, out var title) ? title : page.NotionTitle))
            .OrderBy(page => page.Title, TitleOrder)
            .ThenBy(page => page.NotionPageId, StringComparer.Ordinal)
            .ToList();

        return new NotionOverview(root, sourceCount, await LastRunAsync(campaignId, cancellationToken), exclusions);
    }

    public async Task<NotionSyncRunDto?> LastRunAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        var run = await dbContext.NotionSyncRuns.AsNoTracking()
            .Where(row => row.CampaignId == campaignId)
            .OrderByDescending(row => row.CreatedAt)
            .ThenByDescending(row => row.Id)
            .FirstOrDefaultAsync(cancellationToken);

        return run is null ? null : ToDto(run);
    }

    private static NotionSyncRunDto ToDto(NotionSyncRun run) => new(
        CanonicalUuid.Format(run.Id),
        run.State switch
        {
            NotionSyncRunState.Queued => NotionSyncRunStateDto.Queued,
            NotionSyncRunState.Reading => NotionSyncRunStateDto.Reading,
            NotionSyncRunState.Applying => NotionSyncRunStateDto.Applying,
            NotionSyncRunState.Succeeded => NotionSyncRunStateDto.Succeeded,
            NotionSyncRunState.Failed => NotionSyncRunStateDto.Failed,
            _ => throw new InvalidOperationException($"Unknown Notion sync run state {run.State}.")
        },
        run.Incomplete,
        run.PagesFound,
        run.PagesRead,
        run.Created,
        run.Updated,
        run.Unchanged,
        run.Removed,
        run.Excluded,
        run.Empty,
        Warnings(run),
        run.ErrorCode,
        run.Attempts,
        run.StartedAt,
        run.FinishedAt);

    /// <summary>Persisted JSON is parsed and checked before it is returned (`AGENTS.md`, external data).</summary>
    private static IReadOnlyList<NotionSyncWarningDto> Warnings(NotionSyncRun run)
    {
        var warnings = JsonSerializer.Deserialize<List<NotionSyncWarningDto>>(run.Warnings, Json)
            ?? throw new InvalidOperationException($"The warnings of Notion sync run {run.Id} are not a JSON array.");
        return warnings.Any(warning => warning is null or { NotionPageId: null } or { Title: null } or { Kind: null })
            ? throw new InvalidOperationException($"Notion sync run {run.Id} has a warning without its page, title or kind.")
            : warnings;
    }
}
