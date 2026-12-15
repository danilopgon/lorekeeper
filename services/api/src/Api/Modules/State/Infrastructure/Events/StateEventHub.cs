using Api.Common.Events;
using Api.Modules.State.Application.StateEvents;

namespace Api.Modules.State.Infrastructure.Events;

public sealed class StateEventHub : IStateEvents, IStateEventStream
{
    private readonly CampaignSignalHub<StateSignal> _signals = new();

    public void Changed(Guid campaignId, Guid? sourceId) => _signals.Publish(campaignId, new StateSignal(campaignId, sourceId));

    public IAsyncEnumerable<StateSignal> SubscribeAsync(Guid campaignId, CancellationToken cancellationToken) =>
        _signals.SubscribeAsync(campaignId, cancellationToken);
}
