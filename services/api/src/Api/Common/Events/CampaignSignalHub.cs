using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace Api.Common.Events;

/// <summary>
/// In-process fan-out of a module's change signals, per campaign or of all of them; it assumes a single API instance
/// (ADR-010). A subscriber that falls behind by more than <see cref="SubscriberCapacity"/> signals has its stream closed
/// instead of silently losing changes, so it reconnects and reloads the state.
/// </summary>
/// <param name="coalesce">
/// Keep at most one pending signal per subscriber and drop the rest, for signals that only say «read the current state
/// again»: one pending signal stands for any number of them, so a subscriber never falls behind.
/// </param>
public sealed class CampaignSignalHub<TSignal>(bool coalesce = false)
{
    public const int SubscriberCapacity = 256;

    private readonly Lock _gate = new();
    private readonly HashSet<Subscription> _subscriptions = [];

    public void Publish(Guid campaignId, TSignal signal)
    {
        Subscription[] targets;
        lock (_gate)
        {
            targets = [.. _subscriptions.Where(subscription => subscription.CampaignId is null || subscription.CampaignId == campaignId)];
        }

        foreach (var subscription in targets)
        {
            if (!subscription.TryWrite(signal))
            {
                subscription.Dispose();
            }
        }
    }

    /// <param name="campaignId">The campaign to follow, or null for all of them.</param>
    public ISignalSubscription<TSignal> Subscribe(Guid? campaignId)
    {
        var subscription = new Subscription(this, campaignId, coalesce);
        lock (_gate)
        {
            _subscriptions.Add(subscription);
        }

        return subscription;
    }

    public async IAsyncEnumerable<TSignal> SubscribeAsync(Guid campaignId, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var subscription = Subscribe(campaignId);
        await foreach (var signal in subscription.Signals.ReadAllAsync(cancellationToken))
        {
            yield return signal;
        }
    }

    public int SubscriberCount(Guid campaignId)
    {
        lock (_gate)
        {
            return _subscriptions.Count(subscription => subscription.CampaignId == campaignId);
        }
    }

    private void Remove(Subscription subscription)
    {
        lock (_gate)
        {
            _subscriptions.Remove(subscription);
        }
    }

    private sealed class Subscription(CampaignSignalHub<TSignal> hub, Guid? campaignId, bool coalesce) : ISignalSubscription<TSignal>
    {
        // DropWrite still answers true to TryWrite, so a coalescing subscriber is never closed.
        private readonly Channel<TSignal> _channel = Channel.CreateBounded<TSignal>(new BoundedChannelOptions(coalesce ? 1 : SubscriberCapacity)
        {
            SingleReader = true,
            FullMode = coalesce ? BoundedChannelFullMode.DropWrite : BoundedChannelFullMode.Wait
        });

        public Guid? CampaignId => campaignId;

        public ChannelReader<TSignal> Signals => _channel.Reader;

        public bool TryWrite(TSignal signal) => _channel.Writer.TryWrite(signal);

        /// <summary>Ends the stream after the signals already buffered.</summary>
        public void Dispose()
        {
            hub.Remove(this);
            _channel.Writer.TryComplete();
        }
    }
}

/// <summary>Registered from the moment it is created until it is disposed; the reader completes if it falls behind.</summary>
public interface ISignalSubscription<TSignal> : IDisposable
{
    ChannelReader<TSignal> Signals { get; }
}
