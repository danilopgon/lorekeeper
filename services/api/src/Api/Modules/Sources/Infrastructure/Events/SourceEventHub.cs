using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.SourceEvents;

namespace Api.Modules.Sources.Infrastructure.Events;

/// <summary>
/// In-process fan-out of source signals per campaign; it assumes a single API instance (ADR-010).
/// A subscriber that falls behind by more than <see cref="SubscriberCapacity"/> signals has its stream closed
/// instead of silently losing changes, so the client reconnects and reloads the state.
/// </summary>
public sealed class SourceEventHub : ISourceEvents, ISourceEventStream
{
    public const int SubscriberCapacity = 256;

    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, HashSet<Channel<SourceSignal>>> _subscribers = [];

    public void Changed(SourceKey source) => Publish(new SourceSignal(source, IsRemoval: false));

    public void Removed(SourceKey source) => Publish(new SourceSignal(source, IsRemoval: true));

    public async IAsyncEnumerable<SourceSignal> SubscribeAsync(Guid campaignId, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var channel = Channel.CreateBounded<SourceSignal>(new BoundedChannelOptions(SubscriberCapacity)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.Wait
        });
        Add(campaignId, channel);

        try
        {
            await foreach (var signal in channel.Reader.ReadAllAsync(cancellationToken))
            {
                yield return signal;
            }
        }
        finally
        {
            Remove(campaignId, channel);
        }
    }

    public int SubscriberCount(Guid campaignId)
    {
        lock (_gate)
        {
            return _subscribers.TryGetValue(campaignId, out var channels) ? channels.Count : 0;
        }
    }

    private void Publish(SourceSignal signal)
    {
        Channel<SourceSignal>[] targets;
        lock (_gate)
        {
            if (!_subscribers.TryGetValue(signal.Source.CampaignId, out var channels))
            {
                return;
            }

            targets = [.. channels];
        }

        foreach (var channel in targets)
        {
            if (!channel.Writer.TryWrite(signal))
            {
                channel.Writer.TryComplete();
                Remove(signal.Source.CampaignId, channel);
            }
        }
    }

    private void Add(Guid campaignId, Channel<SourceSignal> channel)
    {
        lock (_gate)
        {
            if (!_subscribers.TryGetValue(campaignId, out var channels))
            {
                channels = [];
                _subscribers[campaignId] = channels;
            }

            channels.Add(channel);
        }
    }

    private void Remove(Guid campaignId, Channel<SourceSignal> channel)
    {
        lock (_gate)
        {
            if (_subscribers.TryGetValue(campaignId, out var channels) && channels.Remove(channel) && channels.Count == 0)
            {
                _subscribers.Remove(campaignId);
            }
        }
    }
}
