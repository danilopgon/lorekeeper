using Api.Common.Persistence;
using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.ProcessSourceVersion;
using Api.Modules.Sources.Domain;
using Api.Modules.Sources.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Sources.Infrastructure.Ingestion;

public sealed class IngestionJobQueue(SourcesDbContext dbContext)
{
    /// <summary>Fails jobs whose last attempt crashed, then claims the next due job of one lane.</summary>
    public async Task<IngestionClaim> ClaimNextAsync(
        DateTimeOffset now, TimeSpan lease, int maxAttempts, IngestionJobKind lane, CancellationToken cancellationToken)
    {
        var kind = SnakeCaseEnumConverter<IngestionJobKind>.Name(lane);
        var exhausted = await FailExhaustedExpiredLeasesAsync(now, maxAttempts, kind, cancellationToken);

        var claimed = await dbContext.Database.SqlQuery<ClaimedRow>(
            $"""
            UPDATE source_ingestion_jobs
            SET state = 'processing',
                attempts = attempts + 1,
                lease_expires_at = {now + lease},
                updated_at = {now}
            WHERE id = (
                SELECT id
                FROM source_ingestion_jobs
                WHERE kind = {kind}
                  AND ((state = 'queued' AND next_attempt_at <= {now})
                    OR (state = 'processing' AND lease_expires_at < {now}))
                ORDER BY next_attempt_at
                LIMIT 1
                FOR UPDATE SKIP LOCKED)
            RETURNING id AS "JobId", campaign_id AS "CampaignId", source_version_id AS "SourceVersionId", attempts AS "Attempts",
                lease_expires_at AS "LeaseExpiresAt", kind AS "Kind",
                (SELECT source_id FROM source_versions WHERE source_versions.id = source_ingestion_jobs.source_version_id) AS "SourceId"
            """).ToListAsync(cancellationToken);

        var job = claimed.Count == 0
            ? null
            : new ClaimedIngestionJob(claimed[0].JobId, claimed[0].CampaignId, claimed[0].SourceId, claimed[0].SourceVersionId, claimed[0].Attempts,
                claimed[0].LeaseExpiresAt, SnakeCaseEnumConverter<IngestionJobKind>.Parse(claimed[0].Kind));

        return new IngestionClaim(job, exhausted);
    }

    /// <summary>
    /// A worker that crashed on its last attempt leaves the job processing; reclaiming it would exceed the retry limit.
    /// Each lane fails only its own kind, between its own jobs, so it never fails a job the other lane is still running.
    /// </summary>
    private async Task<IReadOnlyList<SourceKey>> FailExhaustedExpiredLeasesAsync(
        DateTimeOffset now, int maxAttempts, string kind, CancellationToken cancellationToken) =>
        (await dbContext.Database.SqlQuery<SourceKeyRow>(
            $"""
            UPDATE source_ingestion_jobs
            SET state = 'failed',
                lease_expires_at = NULL,
                error_code = CASE kind WHEN 'embed' THEN {SourceIngestionJob.EmbeddingUnavailableCode} ELSE {SourceIngestionJob.UnavailableCode} END,
                updated_at = {now}
            WHERE kind = {kind} AND state = 'processing' AND lease_expires_at < {now} AND attempts >= {maxAttempts}
            RETURNING campaign_id AS "CampaignId",
                (SELECT source_id FROM source_versions WHERE source_versions.id = source_ingestion_jobs.source_version_id) AS "SourceId"
            """).ToListAsync(cancellationToken))
        .Select(row => new SourceKey(row.CampaignId, row.SourceId))
        .ToList();

    /// <returns>Whether the failure was recorded; a stale claim records nothing.</returns>
    public async Task<bool> RecordFailureAsync(ClaimedIngestionJob job, IngestionFailureOutcome outcome, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var state = outcome.State == IngestionJobState.Failed ? "failed" : "queued";

        return await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE source_ingestion_jobs
            SET state = {state},
                next_attempt_at = COALESCE({outcome.NextAttemptAt}, next_attempt_at),
                lease_expires_at = NULL,
                error_code = {outcome.ErrorCode},
                updated_at = {now}
            WHERE id = {job.JobId} AND campaign_id = {job.CampaignId} AND state = 'processing' AND attempts = {job.Attempts}
                AND lease_expires_at = {job.LeaseExpiresAt}
            """,
            cancellationToken) > 0;
    }

    private sealed record ClaimedRow(Guid JobId, Guid CampaignId, Guid SourceVersionId, int Attempts, DateTimeOffset LeaseExpiresAt, string Kind, Guid SourceId);

    private sealed record SourceKeyRow(Guid CampaignId, Guid SourceId);
}

/// <param name="Job">The claimed job, or null when none is due.</param>
/// <param name="Exhausted">Sources whose job was failed because its last attempt crashed.</param>
public sealed record IngestionClaim(ClaimedIngestionJob? Job, IReadOnlyList<SourceKey> Exhausted);
