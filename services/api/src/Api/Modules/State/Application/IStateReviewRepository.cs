using Api.Modules.State.Domain;

namespace Api.Modules.State.Application;

/// <summary>
/// Persistence of what the GM decides. Each lock holds its row until <see cref="SaveAsync"/> or <see cref="ReleaseAsync"/>;
/// an entity is always locked before a proposal, so two requests or a run never wait for each other.
/// </summary>
public interface IStateReviewRepository
{
    /// <summary>The entity with its names, or null when the campaign has none with that id.</summary>
    Task<StateEntity?> LockEntityAsync(Guid campaignId, Guid entityId, CancellationToken cancellationToken);

    Task<StateFact?> LockFactAsync(Guid campaignId, Guid factId, CancellationToken cancellationToken);

    Task<StateProposal?> LockProposalAsync(Guid campaignId, Guid proposalId, CancellationToken cancellationToken);

    Task<bool> IsNameTakenAsync(Guid campaignId, string name, CancellationToken cancellationToken);

    void Add(StateEntity entity);

    void Add(StateFact fact);

    /// <summary>With its facts; its proposals lose their match.</summary>
    void Delete(StateEntity entity);

    void Delete(StateFact fact);

    /// <summary>False, saving nothing, when a name or alias belongs to another entity of the campaign.</summary>
    Task<bool> SaveAsync(CancellationToken cancellationToken);

    Task ReleaseAsync(CancellationToken cancellationToken);
}
