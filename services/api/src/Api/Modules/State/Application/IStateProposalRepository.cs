using Api.Modules.Sources.Application.PublishedSources;
using Api.Modules.State.Application.Proposing;
using Api.Modules.State.Domain;

namespace Api.Modules.State.Application;

/// <summary>Persistence of proposal runs and what they write: proposals, never entities or facts (`03`).</summary>
public interface IStateProposalRepository
{
    Task<IReadOnlySet<Guid>> GetSeenVersionsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Records a published version as seen and, when <paramref name="propose"/>, queues its run in the same transaction.
    /// Returns false, changing nothing, when the version was already seen.
    /// </summary>
    Task<bool> SeeAsync(PublishedSource source, bool propose, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Queues a run of a published version at the GM's request, or queues its finished run again with its attempts
    /// restarted. The version counts as seen from then on. Returns false, changing nothing, while a run is in progress.
    /// </summary>
    Task<bool> RequestRunAsync(PublishedSource source, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>The campaign's entities and facts, and every proposal of the source so far.</summary>
    Task<StateKnowledge> GetKnowledgeAsync(Guid campaignId, Guid sourceId, CancellationToken cancellationToken);

    /// <summary>Extends the claim's lease; false when the run is no longer this worker's.</summary>
    Task<bool> RenewAsync(ClaimedProposalRun claim, DateTimeOffset leaseExpiresAt, CancellationToken cancellationToken);

    /// <summary>
    /// Ends the run and stores its proposals, deleting the source's pending ones that are stale, in one transaction.
    /// Returns false, changing nothing, when the claim is no longer current.
    /// </summary>
    Task<bool> CompleteAsync(
        ClaimedProposalRun claim, ProposalSource source, IReadOnlyList<StateProposal> proposals, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Deletes a claimed run whose version is gone or may not propose any more.</summary>
    Task DiscardAsync(ClaimedProposalRun claim, CancellationToken cancellationToken);
}

/// <param name="ClaimId">Identifies this claim of the run; a later claim has another.</param>
public sealed record ClaimedProposalRun(Guid RunId, Guid ClaimId, Guid CampaignId, Guid SourceId, Guid SourceVersionId, int Attempts);
