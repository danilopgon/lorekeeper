using Api.Modules.State.Application.StateEvents;
using Api.Modules.State.Domain;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.State.Application.EditStateFact;


public sealed class EditStateFactHandler(
    StateLookup lookup, IStateReviewRepository state, StateView view, IStateEvents events, TimeProvider timeProvider)
    : IRequestHandler<EditStateFactCommand, Result<StateFactDto>>
{
    public async Task<Result<StateFactDto>> Handle(EditStateFactCommand command, CancellationToken cancellationToken)
    {
        var key = await lookup.FindKeyAsync(command.CampaignId, StateId.Fact, command.FactId, cancellationToken);
        if (!key.IsSuccess)
        {
            return key.Error!;
        }

        var factKey = StateInput.Key(command.Key);
        var value = StateInput.Value(command.Value);
        if (StateInput.Combine(factKey.Error, value.Error) is { } invalid)
        {
            return invalid;
        }

        var (campaignId, factId) = key.Value;
        await state.LockAsync(campaignId, cancellationToken);
        if (await state.FindFactAsync(campaignId, factId, cancellationToken) is not { } fact)
        {
            await state.ReleaseAsync(cancellationToken);
            return StateId.Fact.NotFound;
        }

        fact.Edit(factKey.Value, value.Value, timeProvider.GetUtcNow());
        await state.SaveAsync(cancellationToken);
        events.Changed(campaignId, sourceId: null);
        return await view.FindFactAsync(campaignId, factId, cancellationToken);
    }
}

public sealed record EditStateFactCommand(string CampaignId, string FactId, string? Key, string? Value) : IRequest<Result<StateFactDto>>;
