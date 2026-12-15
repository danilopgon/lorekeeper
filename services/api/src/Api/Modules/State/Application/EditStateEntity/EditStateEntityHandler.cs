using Api.Modules.State.Application.StateEvents;
using Api.Modules.State.Domain;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.State.Application.EditStateEntity;


public sealed class EditStateEntityHandler(
    StateLookup lookup, IStateReviewRepository state, StateView view, IStateEvents events, TimeProvider timeProvider)
    : IRequestHandler<EditStateEntityCommand, Result<StateEntityDto>>
{
    public async Task<Result<StateEntityDto>> Handle(EditStateEntityCommand command, CancellationToken cancellationToken)
    {
        var key = await lookup.FindKeyAsync(command.CampaignId, StateId.Entity, command.EntityId, cancellationToken);
        if (!key.IsSuccess)
        {
            return key.Error!;
        }

        var name = StateInput.Name(command.Name);
        var aliases = StateInput.Aliases(command.Aliases);
        var kind = StateInput.Kind(command.Kind);
        if (StateInput.Combine(name.Error, aliases.Error, kind.Error) is { } invalid)
        {
            return invalid;
        }

        var (campaignId, entityId) = key.Value;
        await state.LockAsync(campaignId, cancellationToken);
        if (await state.FindEntityAsync(campaignId, entityId, cancellationToken) is not { } entity)
        {
            await state.ReleaseAsync(cancellationToken);
            return StateId.Entity.NotFound;
        }

        entity.Edit(name.Value, aliases.Value, kind.Value, timeProvider.GetUtcNow());
        if (!await state.SaveAsync(cancellationToken))
        {
            return StateErrors.NameConflict;
        }

        events.Changed(campaignId, sourceId: null);
        return await view.FindEntityAsync(campaignId, entityId, cancellationToken);
    }
}

public sealed record EditStateEntityCommand(
    string CampaignId, string EntityId, string? Name, IReadOnlyList<string?>? Aliases, string? Kind) : IRequest<Result<StateEntityDto>>;
