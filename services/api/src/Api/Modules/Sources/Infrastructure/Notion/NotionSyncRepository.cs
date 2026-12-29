using Api.Modules.Sources.Application.SyncNotion;
using Api.Modules.Sources.Domain;
using Api.Modules.Sources.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Sources.Infrastructure.Notion;

/// <summary>Sync runs on the ADR-009 mechanism in Sources' own table; every write for a claimed run checks its claim.</summary>
public sealed class NotionSyncRepository(SourcesDbContext dbContext) : INotionSyncRepository
{
    public async Task<NotionSyncClaim> ClaimNextAsync(DateTimeOffset now, TimeSpan lease, int maxAttempts, CancellationToken cancellationToken)
    {
        // Reclaiming a run that crashed on its last attempt would exceed the retry limit.
        var exhausted = await dbContext.Database.SqlQuery<Guid>(
            $"""
            WITH failed AS (
                UPDATE notion_sync_runs
                SET state = 'failed', lease_expires_at = NULL, claim_id = NULL, error_code = {NotionSyncRun.FailedCode},
                    finished_at = {now}, updated_at = {now}
                WHERE state IN ('reading', 'applying') AND lease_expires_at < {now} AND attempts >= {maxAttempts}
                RETURNING id, campaign_id),
            unstaged AS (
                DELETE FROM notion_staged_pages WHERE run_id IN (SELECT id FROM failed))
            SELECT campaign_id AS "Value" FROM failed
            """).ToListAsync(cancellationToken);

        var claimed = await dbContext.Database.SqlQuery<ClaimedNotionSyncRun>(
            $"""
            UPDATE notion_sync_runs
            SET state = 'reading',
                attempts = attempts + 1,
                lease_expires_at = {now + lease},
                claim_id = {Guid.NewGuid()},
                started_at = COALESCE(started_at, {now}),
                updated_at = {now}
            WHERE id = (
                SELECT id
                FROM notion_sync_runs
                WHERE (state = 'queued' AND next_attempt_at <= {now})
                    OR (state IN ('reading', 'applying') AND lease_expires_at < {now} AND attempts < {maxAttempts})
                ORDER BY next_attempt_at
                LIMIT 1
                FOR UPDATE SKIP LOCKED)
            RETURNING id AS "RunId", claim_id AS "ClaimId", campaign_id AS "CampaignId", root_page_id AS "RootPageId",
                attempts AS "Attempts"
            """).ToListAsync(cancellationToken);

        return new NotionSyncClaim(claimed.SingleOrDefault(), exhausted);
    }

    public async Task<bool> StartReadingAsync(ClaimedNotionSyncRun run, CancellationToken cancellationToken)
    {
        var claimed = await dbContext.Database.SqlQuery<Guid>(
            $"""
            WITH run AS (
                UPDATE notion_sync_runs
                SET pages_found = 0, pages_read = 0, incomplete = FALSE, warnings = '[]'::jsonb,
                    created = 0, updated = 0, unchanged = 0, removed = 0, excluded = 0, empty = 0
                WHERE id = {run.RunId} AND campaign_id = {run.CampaignId} AND claim_id = {run.ClaimId}
                RETURNING id),
            unstaged AS (
                DELETE FROM notion_staged_pages WHERE run_id IN (SELECT id FROM run))
            SELECT id AS "Value" FROM run
            """).ToListAsync(cancellationToken);
        return claimed.Count == 1;
    }

    public async Task<bool> StageAsync(
        ClaimedNotionSyncRun run,
        NotionStagedPage page,
        int pagesFound,
        int pagesRead,
        DateTimeOffset leaseExpiresAt,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var renewed = await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE notion_sync_runs
            SET pages_found = {pagesFound}, pages_read = {pagesRead}, lease_expires_at = {leaseExpiresAt}, updated_at = {now}
            WHERE id = {run.RunId} AND campaign_id = {run.CampaignId} AND claim_id = {run.ClaimId} AND state = 'reading'
            """,
            cancellationToken);
        if (renewed != 1)
        {
            return false;
        }

        dbContext.NotionStagedPages.Add(page);
        await dbContext.SaveChangesAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> FinishReadingAsync(
        ClaimedNotionSyncRun run, NotionReadSummary summary, DateTimeOffset leaseExpiresAt, DateTimeOffset now, CancellationToken cancellationToken) =>
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE notion_sync_runs
            SET state = 'applying', pages_found = {summary.PagesFound}, pages_read = {summary.PagesRead},
                incomplete = {summary.Incomplete}, warnings = {summary.Warnings}::jsonb,
                lease_expires_at = {leaseExpiresAt}, updated_at = {now}
            WHERE id = {run.RunId} AND campaign_id = {run.CampaignId} AND claim_id = {run.ClaimId} AND state = 'reading'
            """,
            cancellationToken) == 1;

    public async Task<IReadOnlyList<NotionStagedTitle>> StagedTitlesAsync(ClaimedNotionSyncRun run, CancellationToken cancellationToken) =>
        await dbContext.NotionStagedPages
            .AsNoTracking()
            .Where(page => page.RunId == run.RunId && page.CampaignId == run.CampaignId)
            .OrderBy(page => page.Ordinal)
            .Select(page => new NotionStagedTitle(page.NotionPageId, page.Ordinal, page.NotionTitle))
            .ToListAsync(cancellationToken);

    public Task<NotionStagedPage?> StagedPageAsync(ClaimedNotionSyncRun run, int ordinal, CancellationToken cancellationToken) =>
        dbContext.NotionStagedPages
            .AsNoTracking()
            .SingleOrDefaultAsync(
                page => page.RunId == run.RunId && page.CampaignId == run.CampaignId && page.Ordinal == ordinal,
                cancellationToken);

    public async Task<IReadOnlyList<NotionSourcePage>> LinksAsync(Guid campaignId, CancellationToken cancellationToken) =>
        await dbContext.NotionPages.AsNoTracking().Where(page => page.CampaignId == campaignId).ToListAsync(cancellationToken);

    public Task<NotionSourcePage?> LinkAsync(Guid campaignId, string notionPageId, CancellationToken cancellationToken) =>
        dbContext.NotionPages.SingleOrDefaultAsync(page => page.CampaignId == campaignId && page.NotionPageId == notionPageId, cancellationToken);

    public void AddLink(NotionSourcePage link) => dbContext.NotionPages.Add(link);

    public void DeleteLink(NotionSourcePage link) => dbContext.NotionPages.Remove(link);

    public async Task<bool> RecordAppliedAsync(
        ClaimedNotionSyncRun run, NotionApplySummary summary, DateTimeOffset leaseExpiresAt, DateTimeOffset now, CancellationToken cancellationToken) =>
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE notion_sync_runs
            SET created = {summary.Created}, updated = {summary.Updated}, unchanged = {summary.Unchanged},
                removed = {summary.Removed}, excluded = {summary.Excluded}, empty = {summary.Empty},
                warnings = {summary.Warnings}::jsonb, lease_expires_at = {leaseExpiresAt}, updated_at = {now}
            WHERE id = {run.RunId} AND campaign_id = {run.CampaignId} AND claim_id = {run.ClaimId} AND state = 'applying'
            """,
            cancellationToken) == 1;

    public async Task<bool> SucceedAsync(ClaimedNotionSyncRun run, string rootTitle, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var succeeded = await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE notion_sync_runs
            SET state = 'succeeded', lease_expires_at = NULL, claim_id = NULL, error_code = NULL, finished_at = {now}, updated_at = {now}
            WHERE id = {run.RunId} AND campaign_id = {run.CampaignId} AND claim_id = {run.ClaimId} AND state = 'applying'
            """,
            cancellationToken);
        if (succeeded != 1)
        {
            return false;
        }

        await DeleteStagedAsync(run, cancellationToken);

        // The root may have changed since the run was queued; only the root it read gets its title.
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE notion_connections SET root_title = {rootTitle}
            WHERE campaign_id = {run.CampaignId} AND root_page_id = {run.RootPageId}
            """,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task RecordFailureAsync(
        ClaimedNotionSyncRun run, DateTimeOffset? retryAt, string? errorCode, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var recorded = await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE notion_sync_runs
            SET state = {(retryAt is null ? "failed" : "queued")},
                next_attempt_at = COALESCE({retryAt}, next_attempt_at),
                lease_expires_at = NULL,
                claim_id = NULL,
                error_code = {errorCode},
                finished_at = {(retryAt is null ? now : (DateTimeOffset?)null)},
                updated_at = {now}
            WHERE id = {run.RunId} AND campaign_id = {run.CampaignId} AND claim_id = {run.ClaimId}
            """,
            cancellationToken);
        if (recorded == 1)
        {
            await DeleteStagedAsync(run, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private Task DeleteStagedAsync(ClaimedNotionSyncRun run, CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM notion_staged_pages WHERE run_id = {run.RunId} AND campaign_id = {run.CampaignId}",
            cancellationToken);
}
