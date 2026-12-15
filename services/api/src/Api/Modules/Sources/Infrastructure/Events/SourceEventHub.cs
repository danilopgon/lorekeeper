using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.SourceEvents;

namespace Api.Modules.Sources.Infrastructure.Events;

/// <summary>
/// In-process fan-out of source signals, per campaign or of all of them; it assumes a single API instance (ADR-010).
/// A subscriber that falls behind by more than <see cref="SubscriberCapacity"/> signals has its stream closed
/// instead of silently losing changes, so it reconnects and reloads the state.
/// </summary>
public sealed class SourceEventHub : ISourceEvents, ISourceEventStream, ISourceChanges
{
    public const int SubscriberCapacity = 256;

    private readonly Lock _gate = new();
    private readonly HashSet<Subscription> _subscriptions = [];

    public void Changed(SourceKey source) => Publish(new SourceSignal(source, IsRemoval: false));

    public void Removed(SourceKey source) => Publish(new SourceSignal(source, IsRemoval: true));

    public async IAsyncEnumerable<SourceSignal> SubscribeAsync(Guid campaignId, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var subscription = Subscribe(campaignId);
        await foreach (var signal in subscription.Signals.ReadAllAsync(cancellationToken))
        {
            yield return signal;
        }
    }

    public ISourceSubscription SubscribeToAll() => Subscribe(campaignId: null);

    public int SubscriberCount(Guid campaignId)
    {
        lock (_gate)
        {
            return _subscriptions.Count(subscription => subscription.CampaignId == campaignId);
        }
    }

    private Subscription Subscribe(Guid? campaignId)
    {
        var subscription = new Subscription(this, campaignId);
        lock (_gate)
        {
            _subscriptions.Add(subscription);
        }

        return subscription;
    }

    private void Publish(SourceSignal signal)
    {
        Subscription[] targets;
        lock (_gate)
        {
            targets = [.. _subscriptions.Where(subscription => subscription.CampaignId is null || subscription.CampaignId == signal.Source.CampaignId)];
        }

        foreach (var subscription in targets)
        {
            if (!subscription.TryWrite(signal))
            {
                subscription.Dispose();
            }
        }
    }

    private void Remove(Subscription subscription)
    {
        lock (_gate)
        {
            _subscriptions.Remove(subscription);
        }
    }

    /// <param name="campaignId">The campaign it follows, or null for all of them.</param>
    private sealed class Subscription(SourceEventHub hub, Guid? campaignId) : ISourceSubscription
    {
        private readonly Channel<SourceSignal> _channel = Channel.CreateBounded<SourceSignal>(new BoundedChannelOptions(SubscriberCapacity)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.Wait
        });

        public Guid? CampaignId => campaignId;

        public ChannelReader<SourceSignal> Signals => _channel.Reader;

        public bool TryWrite(SourceSignal signal) => _channel.Writer.TryWrite(signal);

        /// <summary>Ends the stream after the signals already buffered.</summary>
        public void Dispose()
        {
            hub.Remove(this);
            _channel.Writer.TryComplete();
        }
    }
}
