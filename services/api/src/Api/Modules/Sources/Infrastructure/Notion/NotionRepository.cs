using Api.Modules.Sources.Application.Notion;
using Api.Modules.Sources.Domain;
using Api.Modules.Sources.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Api.Modules.Sources.Infrastructure.Notion;

public sealed class NotionRepository(SourcesDbContext dbContext) : INotionRepository
{
    private const string ActiveRunIndex = "ix_notion_sync_runs_active_campaign";

    /// <summary>Two first roots saved at once: the later one finds the connection the other just queued a run for.</summary>
    private const string ConnectionKey = "PK_notion_connections";

    public Task<NotionConnection?> FindConnectionAsync(Guid campaignId, CancellationToken cancellationToken) =>
        dbContext.NotionConnections.SingleOrDefaultAsync(connection => connection.CampaignId == campaignId, cancellationToken);

    public void AddConnection(NotionConnection connection) => dbContext.NotionConnections.Add(connection);

    public Task<bool> HasActiveRunAsync(Guid campaignId, CancellationToken cancellationToken) =>
        dbContext.NotionSyncRuns.AnyAsync(
            run => run.CampaignId == campaignId
                && (run.State == NotionSyncRunState.Queued || run.State == NotionSyncRunState.Reading || run.State == NotionSyncRunState.Applying),
            cancellationToken);

    public Task<bool> HasNotionSourcesAsync(Guid campaignId, CancellationToken cancellationToken) =>
        dbContext.Sources.AnyAsync(
            source => source.CampaignId == campaignId && source.Origin == SourceOrigin.Notion && source.RemovedAt == null,
            cancellationToken);

    public async Task<bool> QueueRunAsync(NotionSyncRun run, string? seenRootPageId, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var storedRoot = await dbContext.Database
            .SqlQuery<string>($"SELECT root_page_id AS \"Value\" FROM notion_connections WHERE campaign_id = {run.CampaignId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (storedRoot != seenRootPageId)
        {
            await transaction.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return false;
        }

        await dbContext.NotionSyncRuns
            .Where(finished => finished.CampaignId == run.CampaignId
                && (finished.State == NotionSyncRunState.Succeeded || finished.State == NotionSyncRunState.Failed))
            .ExecuteDeleteAsync(cancellationToken);
        dbContext.NotionSyncRuns.Add(run);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: ActiveRunIndex or ConnectionKey
        })
        {
            await transaction.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return false;
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> DeleteExclusionAsync(Guid campaignId, string notionPageId, CancellationToken cancellationToken) =>
        await dbContext.NotionPages
            .Where(page => page.CampaignId == campaignId && page.NotionPageId == notionPageId && page.ExcludedAt != null)
            .ExecuteUpdateAsync(
                page => page
                    .SetProperty(link => link.ExcludedAt, (DateTimeOffset?)null)
                    .SetProperty(link => link.SourceId, (Guid?)null)
                    .SetProperty(link => link.TitleEdited, false)
                    .SetProperty(link => link.KnowledgeStatusEdited, false)
                    .SetProperty(link => link.SessionNumberEdited, false),
                cancellationToken) > 0;
}
