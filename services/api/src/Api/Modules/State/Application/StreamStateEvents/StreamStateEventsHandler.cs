using Api.Modules.State.Application.StateEvents;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.State.Application.StreamStateEvents;

public sealed class StreamStateEventsHandler(StateLookup lookup, IStateEventStream stream)
    : IRequestHandler<StreamStateEventsQuery, Result<IAsyncEnumerable<StateChangedEventDto>>>
{
    public async Task<Result<IAsyncEnumerable<StateChangedEventDto>>> Handle(StreamStateEventsQuery query, CancellationToken cancellationToken)
    {
        var campaignId = await lookup.FindCampaignAsync(query.CampaignId, cancellationToken);
        return campaignId.IsSuccess
            ? Result<IAsyncEnumerable<StateChangedEventDto>>.Success(stream.SubscribeAsync(campaignId.Value, cancellationToken).Select(ToEvent))
            : campaignId.Error!;
    }

    private static StateChangedEventDto ToEvent(StateSignal signal) =>
        new(CanonicalUuid.Format(signal.CampaignId), signal.SourceId is { } sourceId ? CanonicalUuid.Format(sourceId) : null);
}

/// <summary>The stream ends when the cancellation token passed to the sender is cancelled: the HTTP request's abort token.</summary>
public sealed record StreamStateEventsQuery(string CampaignId) : IRequest<Result<IAsyncEnumerable<StateChangedEventDto>>>;

public sealed record StateChangedEventDto(string CampaignId, string? SourceId)
{
    public const string EventName = "state-changed";
}
