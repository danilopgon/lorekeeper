using Api.Modules.Sources.Application.SourceEvents;
using Api.Modules.Sources.Infrastructure.Events;
using FluentAssertions;

namespace Unit.Modules.Sources.Infrastructure;

public sealed class NotionSyncEventHubTests
{
    private static readonly Guid Campaign = Guid.NewGuid();

    private readonly NotionSyncEventHub _hub = new();

    [Fact]
    public async Task ARunsManySignalsCoalesceSoASlowSubscriberIsNeverClosed()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var subscription = _hub.SubscribeAsync(Campaign, stop.Token).GetAsyncEnumerator(stop.Token);
        var first = subscription.MoveNextAsync();
        _hub.Changed(Campaign);
        (await first).Should().BeTrue();

        for (var index = 0; index < 1000; index++)
        {
            _hub.Changed(Campaign);
            _hub.Changed(Guid.NewGuid());
        }

        (await subscription.MoveNextAsync()).Should().BeTrue("one pending signal stands for all of them");
        subscription.Current.Should().Be(new NotionSyncSignal(Campaign));
        var next = subscription.MoveNextAsync();
        next.IsCompleted.Should().BeFalse("nothing else is pending");
        _hub.SubscriberCount(Campaign).Should().Be(1);

        _hub.Changed(Campaign);

        (await next).Should().BeTrue();
    }
}
