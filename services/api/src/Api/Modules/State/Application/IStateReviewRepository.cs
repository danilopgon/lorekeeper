using Api.Modules.State.Domain;

namespace Api.Modules.State.Application;

/// <summary>
/// Persistence of what the GM decides. <see cref="LockAsync"/> comes first and holds the campaign's state, against other
/// requests and runs, until <see cref="SaveAsync"/> or <see cref="ReleaseAsync"/>.
/// </summary>
public interface IStateReviewRepository
{
    Task LockAsync(Guid campaignId, CancellationToken cancellationToken);

    /// <summary>The entity with its names, or null when the campaign has none with that id.</summary>
    Task<StateEntity?> FindEntityAsync(Guid campaignId, Guid entityId, CancellationToken cancellationToken);

    Task<StateFact?> FindFactAsync(Guid campaignId, Guid factId, CancellationToken cancellationToken);

    Task<StateProposal?> FindProposalAsync(Guid campaignId, Guid proposalId, CancellationToken cancellationToken);

    Task<bool> IsNameTakenAsync(Guid campaignId, string name, CancellationToken cancellationToken);

    void Add(StateEntity entity);

    void Add(StateFact fact);

    /// <summary>With its facts and the proposals they came from; the other proposals that matched it stay, unmatched.</summary>
    void Delete(StateEntity entity);

    /// <summary>With the proposal it was accepted from, so its source may propose it again.</summary>
    void Delete(StateFact fact);

    /// <summary>False, saving nothing, when a name or alias belongs to another entity of the campaign.</summary>
    Task<bool> SaveAsync(CancellationToken cancellationToken);

    Task ReleaseAsync(CancellationToken cancellationToken);
}
