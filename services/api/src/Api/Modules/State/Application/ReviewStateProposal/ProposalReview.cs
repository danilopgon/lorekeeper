using Api.Modules.Sources.Application.PublishedSources;
using Api.Modules.State.Domain;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.State.Application.ReviewStateProposal;

internal static class ProposalReview
{
    /// <summary>Why a locked proposal cannot be decided: unknown, already decided or stale (`03`); null when it can.</summary>
    public static async Task<Error?> FindRefusalAsync(ISender sender, StateProposal? proposal, CancellationToken cancellationToken)
    {
        if (proposal is null)
        {
            return StateId.Proposal.NotFound;
        }

        if (proposal.State != StateProposalState.Pending)
        {
            return StateErrors.ProposalDecided;
        }

        var published = await sender.Send(new GetPublishedSourceQuery(proposal.CampaignId, proposal.SourceId), cancellationToken);
        return published.Value is { } source && proposal.IsReadFrom(ProposableSource.From(source)) ? null : StateErrors.ProposalStale;
    }
}
