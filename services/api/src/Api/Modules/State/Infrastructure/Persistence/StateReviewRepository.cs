using Api.Modules.State.Application;
using Api.Modules.State.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Api.Modules.State.Infrastructure.Persistence;

public sealed class StateReviewRepository(StateDbContext dbContext) : IStateReviewRepository, IAsyncDisposable
{
    private const string UniqueNames = "PK_state_entity_names";

    private IDbContextTransaction? _transaction;

    public async Task LockAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        _transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await dbContext.LockStateAsync(campaignId, cancellationToken);
    }

    public Task<StateEntity?> FindEntityAsync(Guid campaignId, Guid entityId, CancellationToken cancellationToken) =>
        dbContext.Entities.Include(entity => entity.Names)
            .SingleOrDefaultAsync(entity => entity.Id == entityId && entity.CampaignId == campaignId, cancellationToken);

    public Task<StateFact?> FindFactAsync(Guid campaignId, Guid factId, CancellationToken cancellationToken) =>
        dbContext.Facts.SingleOrDefaultAsync(fact => fact.Id == factId && fact.CampaignId == campaignId, cancellationToken);

    public Task<StateProposal?> FindProposalAsync(Guid campaignId, Guid proposalId, CancellationToken cancellationToken) =>
        dbContext.Proposals.SingleOrDefaultAsync(proposal => proposal.Id == proposalId && proposal.CampaignId == campaignId, cancellationToken);

    public Task<bool> IsNameTakenAsync(Guid campaignId, string name, CancellationToken cancellationToken)
    {
        var form = StateText.MatchForm(name);
        return dbContext.Set<StateEntityName>().AnyAsync(known => known.CampaignId == campaignId && known.MatchForm == form, cancellationToken);
    }

    public void Add(StateEntity entity) => dbContext.Entities.Add(entity);

    public void Add(StateFact fact) => dbContext.Facts.Add(fact);

    public void Delete(StateEntity entity) => dbContext.Entities.Remove(entity);

    public void Delete(StateFact fact) => dbContext.Facts.Remove(fact);

    public async Task<bool> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: UniqueNames
        })
        {
            await ReleaseAsync(cancellationToken);
            return false;
        }

        await EndAsync(commit: true, cancellationToken);
        return true;
    }

    public async Task ReleaseAsync(CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();
        await EndAsync(commit: false, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_transaction is not null)
        {
            await _transaction.DisposeAsync();
            _transaction = null;
        }
    }

    private async Task EndAsync(bool commit, CancellationToken cancellationToken)
    {
        if (_transaction is null)
        {
            return;
        }

        if (commit)
        {
            await _transaction.CommitAsync(cancellationToken);
        }

        await DisposeAsync();
    }
}
