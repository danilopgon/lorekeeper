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

    public async Task<StateEntity?> LockEntityAsync(Guid campaignId, Guid entityId, CancellationToken cancellationToken)
    {
        await LockAsync($"SELECT 1 FROM state_entities WHERE id = {entityId} AND campaign_id = {campaignId} FOR UPDATE", cancellationToken);
        return await dbContext.Entities.Include(entity => entity.Names)
            .SingleOrDefaultAsync(entity => entity.Id == entityId && entity.CampaignId == campaignId, cancellationToken);
    }

    public async Task<StateFact?> LockFactAsync(Guid campaignId, Guid factId, CancellationToken cancellationToken)
    {
        await LockAsync($"SELECT 1 FROM state_facts WHERE id = {factId} AND campaign_id = {campaignId} FOR UPDATE", cancellationToken);
        return await dbContext.Facts.SingleOrDefaultAsync(fact => fact.Id == factId && fact.CampaignId == campaignId, cancellationToken);
    }

    public async Task<StateProposal?> LockProposalAsync(Guid campaignId, Guid proposalId, CancellationToken cancellationToken)
    {
        await LockAsync($"SELECT 1 FROM state_proposals WHERE id = {proposalId} AND campaign_id = {campaignId} FOR UPDATE", cancellationToken);
        return await dbContext.Proposals.SingleOrDefaultAsync(
            proposal => proposal.Id == proposalId && proposal.CampaignId == campaignId, cancellationToken);
    }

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

    /// <summary><c>FOR UPDATE</c> outside a transaction would release the lock at once, so it opens one.</summary>
    /// <remarks>The row is read afterwards, in its own query, because EF cannot read <see cref="CitedFragment"/> from raw SQL.</remarks>
    private async Task LockAsync(FormattableString query, CancellationToken cancellationToken)
    {
        _transaction ??= await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await dbContext.Database.ExecuteSqlInterpolatedAsync(query, cancellationToken);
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
