using Api.Modules.State.Application.StateEvents;
using Api.Modules.State.Domain;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.State.Application.DeleteStateFact;


public sealed class DeleteStateFactHandler(StateLookup lookup, IStateReviewRepository state, IStateEvents events)
    : IRequestHandler<DeleteStateFactCommand, Result<Unit>>
{
    public async Task<Result<Unit>> Handle(DeleteStateFactCommand command, CancellationToken cancellationToken)
    {
        var key = await lookup.FindKeyAsync(command.CampaignId, StateId.Fact, command.FactId, cancellationToken);
        if (!key.IsSuccess)
        {
            return key.Error!;
        }

        await state.LockAsync(key.Value.CampaignId, cancellationToken);
        if (await state.FindFactAsync(key.Value.CampaignId, key.Value.Id, cancellationToken) is not { } fact)
        {
            await state.ReleaseAsync(cancellationToken);
            return StateId.Fact.NotFound;
        }

        state.Delete(fact);
        await state.SaveAsync(cancellationToken);
        events.Changed(key.Value.CampaignId, sourceId: null);
        return Unit.Value;
    }
}

public sealed record DeleteStateFactCommand(string CampaignId, string FactId) : IRequest<Result<Unit>>;
