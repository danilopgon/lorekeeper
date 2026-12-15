using Api.Modules.State.Domain;

namespace Api.Modules.State.Application;

/// <summary>Reads of campaign state (ADR-008).</summary>
public interface IStateQueries
{
    /// <summary>When State was enabled; versions published before it never propose on their own.</summary>
    Task<DateTimeOffset> GetEnabledAtAsync(CancellationToken cancellationToken);

    /// <summary>The campaign's proposal runs by source version.</summary>
    Task<IReadOnlyDictionary<Guid, StateRun>> GetRunsAsync(Guid campaignId, CancellationToken cancellationToken);

    /// <summary>How many proposals are undecided, by what they were read from; whether that is stale depends on the source (`03`).</summary>
    Task<IReadOnlyDictionary<ProposalSource, int>> CountPendingAsync(Guid campaignId, CancellationToken cancellationToken);

    Task<IReadOnlyList<StateEntity>> GetEntitiesAsync(Guid campaignId, CancellationToken cancellationToken);

    Task<IReadOnlyList<StateFact>> GetFactsAsync(Guid campaignId, CancellationToken cancellationToken);

    /// <summary>The undecided proposals, stale ones included, in the order their runs stated them.</summary>
    Task<IReadOnlyList<StateProposal>> GetPendingProposalsAsync(Guid campaignId, CancellationToken cancellationToken);
}

public sealed record StateRun(StateProposalRunState State, int Attempts, string? ErrorCode);
