using Api.Modules.State.Application.StateEvents;
using Api.Modules.State.Domain;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.State.Application.ReviewStateProposal;


/// <summary>A rejected proposal is kept, so a later run does not propose it again (`03`).</summary>
public sealed class RejectStateProposalHandler(
    StateLookup lookup, IStateReviewRepository state, ISender sender, IStateEvents events, TimeProvider timeProvider)
    : IRequestHandler<RejectStateProposalCommand, Result<Unit>>
{
    public async Task<Result<Unit>> Handle(RejectStateProposalCommand command, CancellationToken cancellationToken)
    {
        var key = await lookup.FindKeyAsync(command.CampaignId, StateId.Proposal, command.ProposalId, cancellationToken);
        if (!key.IsSuccess)
        {
            return key.Error!;
        }

        await state.LockAsync(key.Value.CampaignId, cancellationToken);
        var proposal = await state.FindProposalAsync(key.Value.CampaignId, key.Value.Id, cancellationToken);
        var refused = await ProposalReview.FindRefusalAsync(sender, proposal, cancellationToken);
        if (refused is not null || proposal is null)
        {
            await state.ReleaseAsync(cancellationToken);
            return refused ?? StateId.Proposal.NotFound;
        }

        proposal.Decide(StateProposalState.Rejected, timeProvider.GetUtcNow());
        await state.SaveAsync(cancellationToken);
        events.Changed(proposal.CampaignId, proposal.SourceId);
        return Unit.Value;
    }
}

public sealed record RejectStateProposalCommand(string CampaignId, string ProposalId) : IRequest<Result<Unit>>;
