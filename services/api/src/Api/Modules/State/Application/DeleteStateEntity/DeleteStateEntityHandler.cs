using Api.Modules.State.Application.StateEvents;
using Api.Modules.State.Domain;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.State.Application.DeleteStateEntity;


public sealed class DeleteStateEntityHandler(StateLookup lookup, IStateReviewRepository state, IStateEvents events)
    : IRequestHandler<DeleteStateEntityCommand, Result<Unit>>
{
    public async Task<Result<Unit>> Handle(DeleteStateEntityCommand command, CancellationToken cancellationToken)
    {
        var key = await lookup.FindKeyAsync(command.CampaignId, StateId.Entity, command.EntityId, cancellationToken);
        if (!key.IsSuccess)
        {
            return key.Error!;
        }

        await state.LockAsync(key.Value.CampaignId, cancellationToken);
        if (await state.FindEntityAsync(key.Value.CampaignId, key.Value.Id, cancellationToken) is not { } entity)
        {
            await state.ReleaseAsync(cancellationToken);
            return StateId.Entity.NotFound;
        }

        state.Delete(entity);
        await state.SaveAsync(cancellationToken);
        events.Changed(key.Value.CampaignId, sourceId: null);
        return Unit.Value;
    }
}

public sealed record DeleteStateEntityCommand(string CampaignId, string EntityId) : IRequest<Result<Unit>>;
