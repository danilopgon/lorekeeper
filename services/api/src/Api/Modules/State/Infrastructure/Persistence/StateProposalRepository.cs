using Api.Modules.Sources.Application.PublishedSources;
using Api.Modules.State.Application;
using Api.Modules.State.Application.Proposing;
using Api.Modules.State.Domain;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.State.Infrastructure.Persistence;

public sealed class StateProposalRepository(StateDbContext dbContext) : IStateProposalRepository
{
    public async Task<IReadOnlySet<Guid>> GetSeenVersionsAsync(CancellationToken cancellationToken) =>
        await dbContext.SeenVersions.Select(seen => seen.SourceVersionId).ToHashSetAsync(cancellationToken);

    public async Task<bool> SeeAsync(PublishedSource source, bool propose, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        if (!await MarkSeenAsync(source, now, cancellationToken))
        {
            return false;
        }

        if (propose)
        {
            dbContext.Runs.Add(StateProposalRun.Create(source.CampaignId, source.SourceId, source.VersionId, now));
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> RequestRunAsync(PublishedSource source, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // Otherwise the observer would queue the same version again on its first signal.
        await MarkSeenAsync(source, now, cancellationToken);
        var queued = await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO state_proposal_runs
                (id, campaign_id, source_id, source_version_id, state, attempts, next_attempt_at, created_at, updated_at)
            VALUES
                ({Guid.NewGuid()}, {source.CampaignId}, {source.SourceId}, {source.VersionId}, 'queued', 0,
                 {now.ToUniversalTime()}, {now.ToUniversalTime()}, {now.ToUniversalTime()})
            ON CONFLICT (source_version_id) DO UPDATE
            SET state = 'queued', attempts = 0, next_attempt_at = excluded.next_attempt_at, error_code = NULL, updated_at = excluded.updated_at
            WHERE state_proposal_runs.state IN ('succeeded', 'failed')
            """,
            cancellationToken);
        if (queued == 0)
        {
            return false;
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<StateKnowledge> GetKnowledgeAsync(Guid campaignId, Guid sourceId, CancellationToken cancellationToken)
    {
        var entities = await dbContext.Entities.AsNoTracking()
            .Where(entity => entity.CampaignId == campaignId)
            .OrderBy(entity => entity.CreatedAt).ThenBy(entity => entity.Id)
            .Select(entity => new KnownEntity(entity.Id, entity.Kind, entity.Name, entity.Aliases))
            .ToListAsync(cancellationToken);
        var facts = await dbContext.Facts.AsNoTracking()
            .Where(fact => fact.CampaignId == campaignId)
            .Select(fact => new KnownFact(
                fact.EntityId, fact.Key, fact.Value, fact.SessionNumber, fact.KnowledgeStatus, fact.AcceptedAt, fact.SourceId))
            .ToListAsync(cancellationToken);
        var proposals = await dbContext.Proposals.AsNoTracking()
            .Where(proposal => proposal.CampaignId == campaignId && proposal.SourceId == sourceId)
            .Select(proposal => new EarlierProposal(
                proposal.EntityName,
                proposal.MatchedEntityId,
                proposal.Key,
                proposal.Value,
                proposal.State,
                proposal.SourceVersionId,
                proposal.SessionNumber,
                proposal.KnowledgeStatus))
            .ToListAsync(cancellationToken);
        return new StateKnowledge(entities, facts, proposals);
    }

    public async Task<bool> RenewAsync(ClaimedProposalRun claim, DateTimeOffset leaseExpiresAt, CancellationToken cancellationToken) =>
        await Claimed(claim).ExecuteUpdateAsync(
            run => run.SetProperty(row => row.LeaseExpiresAt, leaseExpiresAt.ToUniversalTime()), cancellationToken) > 0;

    public async Task<bool> CompleteAsync(
        ClaimedProposalRun claim, ProposalSource source, IReadOnlyList<StateProposal> proposals, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // The GM may delete a matched entity while the model reads. Entities are locked before proposals, as in every review action.
        Guid?[] matched = [.. proposals.Select(proposal => proposal.MatchedEntityId).Distinct()];
        var existing = await dbContext.Database
            .SqlQuery<Guid>($"SELECT id FROM state_entities WHERE campaign_id = {source.CampaignId} AND id = ANY ({matched}) ORDER BY id FOR KEY SHARE")
            .ToListAsync(cancellationToken);
        foreach (var orphan in proposals.Where(proposal => proposal.MatchedEntityId is { } id && !existing.Contains(id)))
        {
            orphan.Unmatch();
        }

        var completed = await Claimed(claim).ExecuteUpdateAsync(
            run => run
                .SetProperty(row => row.State, StateProposalRunState.Succeeded)
                .SetProperty(row => row.LeaseExpiresAt, (DateTimeOffset?)null)
                .SetProperty(row => row.ClaimId, (Guid?)null)
                .SetProperty(row => row.UpdatedAt, now.ToUniversalTime()),
            cancellationToken);
        if (completed == 0)
        {
            return false;
        }

        // The stale ones (`03`), which the new proposals replace.
        await dbContext.Proposals
            .Where(proposal => proposal.CampaignId == source.CampaignId
                && proposal.SourceId == source.SourceId
                && proposal.State == StateProposalState.Pending
                && (proposal.SourceVersionId != source.VersionId
                    || proposal.SessionNumber != source.SessionNumber
                    || proposal.KnowledgeStatus != source.KnowledgeStatus))
            .ExecuteDeleteAsync(cancellationToken);
        dbContext.Proposals.AddRange(proposals);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public Task DiscardAsync(ClaimedProposalRun claim, CancellationToken cancellationToken) =>
        Claimed(claim).ExecuteDeleteAsync(cancellationToken);

    /// <summary>False when the version was already seen.</summary>
    private async Task<bool> MarkSeenAsync(PublishedSource source, DateTimeOffset now, CancellationToken cancellationToken) =>
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO state_seen_source_versions (source_version_id, campaign_id, source_id, seen_at)
            VALUES ({source.VersionId}, {source.CampaignId}, {source.SourceId}, {now.ToUniversalTime()})
            ON CONFLICT (source_version_id) DO NOTHING
            """,
            cancellationToken) > 0;

    private IQueryable<StateProposalRun> Claimed(ClaimedProposalRun claim) =>
        dbContext.Runs.Where(run => run.Id == claim.RunId && run.CampaignId == claim.CampaignId && run.ClaimId == claim.ClaimId);
}
