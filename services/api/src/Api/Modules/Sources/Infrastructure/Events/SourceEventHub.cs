using Api.Common.Events;
using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.SourceEvents;

namespace Api.Modules.Sources.Infrastructure.Events;

/// <summary>Source signals, per campaign for the event stream or of all of them for another module.</summary>
public sealed class SourceEventHub : ISourceEvents, ISourceEventStream, ISourceChanges
{
    public const int SubscriberCapacity = CampaignSignalHub<SourceSignal>.SubscriberCapacity;

    private readonly CampaignSignalHub<SourceSignal> _signals = new();

    public void Changed(SourceKey source) => _signals.Publish(source.CampaignId, new SourceSignal(source, IsRemoval: false));

    public void Removed(SourceKey source) => _signals.Publish(source.CampaignId, new SourceSignal(source, IsRemoval: true));

    public IAsyncEnumerable<SourceSignal> SubscribeAsync(Guid campaignId, CancellationToken cancellationToken) =>
        _signals.SubscribeAsync(campaignId, cancellationToken);

    public ISignalSubscription<SourceSignal> SubscribeToAll() => _signals.Subscribe(campaignId: null);

    public int SubscriberCount(Guid campaignId) => _signals.SubscriberCount(campaignId);
}
