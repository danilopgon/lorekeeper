using Api.Modules.State.Application;
using Api.Modules.State.Domain;
using Api.Modules.State.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.State.Infrastructure.Proposals;

/// <summary>Claims and failures of proposal runs, with the ADR-009 mechanism in State's own table.</summary>
public sealed class StateProposalRunQueue(StateDbContext dbContext)
{
    /// <summary>Fails runs whose last attempt crashed, then claims the next due run.</summary>
    public async Task<ProposalRunClaim> ClaimNextAsync(DateTimeOffset now, TimeSpan lease, int maxAttempts, CancellationToken cancellationToken)
    {
        // Reclaiming a run that crashed on its last attempt would exceed the retry limit.
        var exhausted = await dbContext.Database.SqlQuery<ExhaustedProposalRun>(
            $"""
            UPDATE state_proposal_runs
            SET state = 'failed', lease_expires_at = NULL, claim_id = NULL, error_code = {StateProposalRun.UnavailableCode}, updated_at = {now}
            WHERE state = 'processing' AND lease_expires_at < {now} AND attempts >= {maxAttempts}
            RETURNING campaign_id AS "CampaignId", source_id AS "SourceId"
            """).ToListAsync(cancellationToken);

        var claimed = await dbContext.Database.SqlQuery<ClaimedProposalRun>(
            $"""
            UPDATE state_proposal_runs
            SET state = 'processing',
                attempts = attempts + 1,
                lease_expires_at = {now + lease},
                claim_id = {Guid.NewGuid()},
                updated_at = {now}
            WHERE id = (
                SELECT id
                FROM state_proposal_runs
                WHERE (state = 'queued' AND next_attempt_at <= {now})
                    OR (state = 'processing' AND lease_expires_at < {now})
                ORDER BY next_attempt_at
                LIMIT 1
                FOR UPDATE SKIP LOCKED)
            RETURNING id AS "RunId", claim_id AS "ClaimId", campaign_id AS "CampaignId", source_id AS "SourceId",
                source_version_id AS "SourceVersionId", attempts AS "Attempts"
            """).ToListAsync(cancellationToken);

        return new ProposalRunClaim(claimed.SingleOrDefault(), exhausted);
    }

    /// <summary>Queues the run again at <paramref name="retryAt"/>, or fails it with <paramref name="errorCode"/>; a stale claim changes nothing.</summary>
    public Task RecordFailureAsync(
        ClaimedProposalRun run, DateTimeOffset? retryAt, string? errorCode, DateTimeOffset now, CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE state_proposal_runs
            SET state = {(retryAt is null ? "failed" : "queued")},
                next_attempt_at = COALESCE({retryAt}, next_attempt_at),
                lease_expires_at = NULL,
                claim_id = NULL,
                error_code = {errorCode},
                updated_at = {now}
            WHERE id = {run.RunId} AND campaign_id = {run.CampaignId} AND claim_id = {run.ClaimId}
            """,
            cancellationToken);
}

/// <param name="Run">The claimed run, or null when none is due.</param>
/// <param name="Exhausted">The runs failed because their last attempt crashed.</param>
public sealed record ProposalRunClaim(ClaimedProposalRun? Run, IReadOnlyList<ExhaustedProposalRun> Exhausted);

public sealed record ExhaustedProposalRun(Guid CampaignId, Guid SourceId);
