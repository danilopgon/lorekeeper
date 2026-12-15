using Api.Modules.Sources.Application.PublishedSources;
using Api.Modules.State.Application.StateEvents;
using Api.Modules.State.Domain;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.State.Application.KeepStateFact;


/// <summary>Mantener: the GM confirms a fact whose source was updated or removed (US-08.7).</summary>
public sealed class KeepStateFactHandler(
    StateLookup lookup, IStateReviewRepository state, ISender sender, StateView view, IStateEvents events, TimeProvider timeProvider)
    : IRequestHandler<KeepStateFactCommand, Result<StateFactDto>>
{
    public async Task<Result<StateFactDto>> Handle(KeepStateFactCommand command, CancellationToken cancellationToken)
    {
        var key = await lookup.FindKeyAsync(command.CampaignId, StateId.Fact, command.FactId, cancellationToken);
        if (!key.IsSuccess)
        {
            return key.Error!;
        }

        var (campaignId, factId) = key.Value;
        await state.LockAsync(campaignId, cancellationToken);
        if (await state.FindFactAsync(campaignId, factId, cancellationToken) is not { } fact)
        {
            await state.ReleaseAsync(cancellationToken);
            return StateId.Fact.NotFound;
        }

        var source = await sender.Send(new GetPublishedSourceQuery(campaignId, fact.SourceId), cancellationToken);
        if (fact.ReviewAgainst(source.Value?.VersionId) is null)
        {
            await state.ReleaseAsync(cancellationToken);
            return StateErrors.FactNotFlagged;
        }

        fact.Keep(source.Value?.VersionId, timeProvider.GetUtcNow());
        await state.SaveAsync(cancellationToken);
        events.Changed(campaignId, sourceId: null);
        return await view.FindFactAsync(campaignId, factId, cancellationToken);
    }
}

public sealed record KeepStateFactCommand(string CampaignId, string FactId) : IRequest<Result<StateFactDto>>;
