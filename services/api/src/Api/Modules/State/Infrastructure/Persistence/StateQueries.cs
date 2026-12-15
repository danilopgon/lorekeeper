using Api.Modules.State.Application;
using Api.Modules.State.Domain;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.State.Infrastructure.Persistence;

public sealed class StateQueries(StateDbContext dbContext) : IStateQueries
{
    public Task<DateTimeOffset> GetEnabledAtAsync(CancellationToken cancellationToken) =>
        dbContext.Activations.Select(activation => activation.EnabledAt).SingleAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, StateRun>> GetRunsAsync(Guid campaignId, CancellationToken cancellationToken) =>
        await dbContext.Runs.AsNoTracking()
            .Where(run => run.CampaignId == campaignId)
            .ToDictionaryAsync(run => run.SourceVersionId, run => new StateRun(run.State, run.Attempts, run.ErrorCode), cancellationToken);

    public async Task<IReadOnlyDictionary<ProposalSource, int>> CountPendingAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        var counts = await dbContext.Proposals.AsNoTracking()
            .Where(proposal => proposal.CampaignId == campaignId && proposal.State == StateProposalState.Pending)
            .GroupBy(proposal => new { proposal.SourceId, proposal.SourceVersionId, proposal.SessionNumber, proposal.KnowledgeStatus })
            .Select(group => new { group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);
        return counts.ToDictionary(
            row => new ProposalSource(campaignId, row.Key.SourceId, row.Key.SourceVersionId, row.Key.SessionNumber, row.Key.KnowledgeStatus),
            row => row.Count);
    }

    public async Task<IReadOnlyList<StateEntity>> GetEntitiesAsync(Guid campaignId, CancellationToken cancellationToken) =>
        await dbContext.Entities.AsNoTracking().Where(entity => entity.CampaignId == campaignId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<StateFact>> GetFactsAsync(Guid campaignId, CancellationToken cancellationToken) =>
        await dbContext.Facts.AsNoTracking().Where(fact => fact.CampaignId == campaignId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<StateProposal>> GetPendingProposalsAsync(Guid campaignId, CancellationToken cancellationToken) =>
        await dbContext.Proposals.AsNoTracking()
            .Where(proposal => proposal.CampaignId == campaignId && proposal.State == StateProposalState.Pending)
            .OrderBy(proposal => proposal.CreatedAt).ThenBy(proposal => proposal.Ordinal)
            .ToListAsync(cancellationToken);
}
