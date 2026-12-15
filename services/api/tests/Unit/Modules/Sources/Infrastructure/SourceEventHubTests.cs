using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.SourceEvents;
using Api.Modules.Sources.Infrastructure.Events;
using FluentAssertions;

namespace Unit.Modules.Sources.Infrastructure;

public sealed class SourceEventHubTests
{
    private static readonly Guid Campaign = Guid.NewGuid();
    private static readonly Guid OtherCampaign = Guid.NewGuid();

    private readonly SourceEventHub _hub = new();

    [Fact]
    public async Task ASubscriberReceivesOnlyItsCampaignsSignalsInOrder()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var subscription = _hub.SubscribeAsync(Campaign, stop.Token).GetAsyncEnumerator(stop.Token);
        var first = subscription.MoveNextAsync();

        var changed = new SourceKey(Campaign, Guid.NewGuid());
        var removed = new SourceKey(Campaign, Guid.NewGuid());
        _hub.Changed(new SourceKey(OtherCampaign, Guid.NewGuid()));
        _hub.Changed(changed);
        _hub.Removed(removed);

        (await first).Should().BeTrue();
        subscription.Current.Should().Be(new SourceSignal(changed, IsRemoval: false));
        (await subscription.MoveNextAsync()).Should().BeTrue();
        subscription.Current.Should().Be(new SourceSignal(removed, IsRemoval: true));
    }

    [Fact]
    public async Task EverySubscriberOfTheCampaignReceivesTheSignal()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var first = _hub.SubscribeAsync(Campaign, stop.Token).GetAsyncEnumerator(stop.Token);
        await using var second = _hub.SubscribeAsync(Campaign, stop.Token).GetAsyncEnumerator(stop.Token);
        var firstNext = first.MoveNextAsync();
        var secondNext = second.MoveNextAsync();

        _hub.Changed(new SourceKey(Campaign, Guid.NewGuid()));

        (await firstNext).Should().BeTrue();
        (await secondNext).Should().BeTrue();
    }

    [Fact]
    public async Task CancellingASubscriptionUnregistersIt()
    {
        using var stop = new CancellationTokenSource();
        var subscription = _hub.SubscribeAsync(Campaign, stop.Token).GetAsyncEnumerator(stop.Token);
        var next = subscription.MoveNextAsync();
        _hub.SubscriberCount(Campaign).Should().Be(1);

        await stop.CancelAsync();

        await FluentActions.Awaiting(async () => await next).Should().ThrowAsync<OperationCanceledException>();
        await subscription.DisposeAsync();
        _hub.SubscriberCount(Campaign).Should().Be(0);
    }

    [Fact]
    public async Task ASubscriberThatFallsBehindIsClosedInsteadOfLosingSignals()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var subscription = _hub.SubscribeAsync(Campaign, stop.Token).GetAsyncEnumerator(stop.Token);
        var first = subscription.MoveNextAsync();
        _hub.Changed(new SourceKey(Campaign, Guid.NewGuid()));
        (await first).Should().BeTrue();

        for (var index = 0; index <= SourceEventHub.SubscriberCapacity; index++)
        {
            _hub.Changed(new SourceKey(Campaign, Guid.NewGuid()));
        }

        var buffered = 0;
        while (await subscription.MoveNextAsync())
        {
            buffered++;
        }

        buffered.Should().Be(SourceEventHub.SubscriberCapacity, "buffered signals are delivered, then the stream ends instead of skipping the overflow");
        _hub.SubscriberCount(Campaign).Should().Be(0);
    }

    [Fact]
    public async Task AFollowerOfEveryCampaignReceivesSignalsFromTheMomentItSubscribes()
    {
        using var subscription = _hub.SubscribeToAll();
        var first = new SourceKey(Campaign, Guid.NewGuid());
        var second = new SourceKey(OtherCampaign, Guid.NewGuid());

        _hub.Changed(first);
        _hub.Removed(second);

        (await subscription.Signals.ReadAsync()).Should().Be(new SourceSignal(first, IsRemoval: false));
        (await subscription.Signals.ReadAsync()).Should().Be(new SourceSignal(second, IsRemoval: true));
    }

    [Fact]
    public async Task AFollowerOfEveryCampaignThatFallsBehindIsClosed()
    {
        using var subscription = _hub.SubscribeToAll();

        for (var index = 0; index <= SourceEventHub.SubscriberCapacity; index++)
        {
            _hub.Changed(new SourceKey(Guid.NewGuid(), Guid.NewGuid()));
        }

        (await subscription.Signals.ReadAllAsync().CountAsync()).Should().Be(SourceEventHub.SubscriberCapacity);
    }
}
