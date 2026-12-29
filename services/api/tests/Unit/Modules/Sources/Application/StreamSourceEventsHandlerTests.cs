using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Api.Modules.Campaigns.Application;
using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.Notion;
using Api.Modules.Sources.Application.SourceEvents;
using Api.Modules.Sources.Application.StreamSourceEvents;
using FluentAssertions;
using NSubstitute;

namespace Unit.Modules.Sources.Application;

public sealed class StreamSourceEventsHandlerTests
{
    private static readonly Guid CampaignId = Guid.NewGuid();

    private readonly ICampaignQueries _campaigns = Substitute.For<ICampaignQueries>();
    private readonly ISourceQueries _queries = Substitute.For<ISourceQueries>();
    private readonly INotionQueries _notion = Substitute.For<INotionQueries>();
    private readonly List<SourceSignal> _signals = [];
    private readonly Channel<NotionSyncSignal> _notionSignals = Channel.CreateUnbounded<NotionSyncSignal>();

    public StreamSourceEventsHandlerTests() =>
        _campaigns.GetByIdAsync(CampaignId, Arg.Any<CancellationToken>()).Returns(new CampaignDto(CampaignId.ToString("D"), "Ash Crown", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch));

    [Theory]
    [InlineData("not-a-uuid", "campaign_id_invalid")]
    [InlineData("8a0f4a43-25e5-4a8f-9d1c-3c1d2a5f0b6e", "campaign_not_found")]
    public async Task TheStreamRequiresAnExistingCampaign(string campaignId, string expected)
    {
        var result = await Handler().Handle(new StreamSourceEventsQuery(campaignId), CancellationToken.None);

        result.Error!.Code.Should().Be(expected);
    }

    [Fact]
    public async Task AChangeIsSentWithTheSourcesCurrentState()
    {
        var source = new SourceKey(CampaignId, Guid.NewGuid());
        var current = SourceDtoFor(source);
        _queries.GetAsync(CampaignId, source.SourceId, Arg.Any<CancellationToken>()).Returns(current);
        _signals.Add(new SourceSignal(source, IsRemoval: false));

        var messages = await ReadAllAsync();

        messages.Should().ContainSingle().Which.Should().Be(SourceEventMessage.Changed(current));
    }

    [Fact]
    public async Task AChangedSourceThatIsGoneByThenIsSentAsRemoved()
    {
        var source = new SourceKey(CampaignId, Guid.NewGuid());
        _signals.Add(new SourceSignal(source, IsRemoval: false));

        var messages = await ReadAllAsync();

        messages.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            EventName = "source-removed",
            Data = new SourceRemovedEventDto(source.SourceId.ToString("D"), CampaignId.ToString("D"))
        });
    }

    [Fact]
    public async Task ARemovalIsSentWithoutReadingTheSource()
    {
        _signals.Add(new SourceSignal(new SourceKey(CampaignId, Guid.NewGuid()), IsRemoval: true));

        var messages = await ReadAllAsync();

        messages.Single().EventName.Should().Be(SourceEventMessage.RemovedEvent);
        await _queries.DidNotReceiveWithAnyArgs().GetAsync(default, default, default);
    }

    [Fact]
    public async Task ANotionRunSignalSendsTheCampaignsLatestRun()
    {
        var run = new NotionSyncRunDto(
            Guid.NewGuid().ToString("D"), NotionSyncRunStateDto.Reading, false, 4, 2, 0, 0, 0, 0, 0, 0, [], null, 1, DateTimeOffset.UnixEpoch, null);
        _notion.LastRunAsync(CampaignId, Arg.Any<CancellationToken>()).Returns(run);
        var gate = new TaskCompletionSource();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var result = await Handler(gate.Task).Handle(new StreamSourceEventsQuery(CampaignId.ToString("D")), stop.Token);
        await using var messages = result.Value!.GetAsyncEnumerator(stop.Token);
        var first = messages.MoveNextAsync();

        _notionSignals.Writer.TryWrite(new NotionSyncSignal(CampaignId));

        (await first).Should().BeTrue();
        messages.Current.Should().Be(SourceEventMessage.NotionSyncChanged(run));
        messages.Current.EventName.Should().Be("notion-sync-changed");
        gate.SetResult();
        (await messages.MoveNextAsync()).Should().BeFalse("the stream ends with the source subscription");
    }

    [Fact]
    public async Task ANotionSignalBeforeTheFirstRunSendsNothing()
    {
        var asked = new TaskCompletionSource();
        _notion.LastRunAsync(CampaignId, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            asked.TrySetResult();
            return Task.FromResult<NotionSyncRunDto?>(null);
        });
        var gate = new TaskCompletionSource();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var result = await Handler(gate.Task).Handle(new StreamSourceEventsQuery(CampaignId.ToString("D")), stop.Token);
        await using var messages = result.Value!.GetAsyncEnumerator(stop.Token);
        var next = messages.MoveNextAsync();

        _notionSignals.Writer.TryWrite(new NotionSyncSignal(CampaignId));
        await asked.Task.WaitAsync(stop.Token);
        gate.SetResult();

        (await next).Should().BeFalse();
    }

    [Fact]
    public async Task DisconnectingReleasesBothSubscriptions()
    {
        var sourceHub = new Api.Modules.Sources.Infrastructure.Events.SourceEventHub();
        var notionHub = new Api.Modules.Sources.Infrastructure.Events.NotionSyncEventHub();
        var handler = new StreamSourceEventsHandler(new SourceLookup(_campaigns), sourceHub, _queries, notionHub, _notion);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var result = await handler.Handle(new StreamSourceEventsQuery(CampaignId.ToString("D")), stop.Token);
        var messages = result.Value!.GetAsyncEnumerator(stop.Token);
        var next = messages.MoveNextAsync();
        while (sourceHub.SubscriberCount(CampaignId) == 0 || notionHub.SubscriberCount(CampaignId) == 0)
        {
            await Task.Delay(10, stop.Token);
        }

        await stop.CancelAsync();
        await FluentActions.Awaiting(async () => await next).Should().ThrowAsync<OperationCanceledException>();
        await messages.DisposeAsync();

        sourceHub.SubscriberCount(CampaignId).Should().Be(0);
        notionHub.SubscriberCount(CampaignId).Should().Be(0);
    }

    private async Task<List<SourceEventMessage>> ReadAllAsync()
    {
        var result = await Handler().Handle(new StreamSourceEventsQuery(CampaignId.ToString("D")), CancellationToken.None);
        var messages = new List<SourceEventMessage>();
        await foreach (var message in result.Value!)
        {
            messages.Add(message);
        }

        return messages;
    }

    private StreamSourceEventsHandler Handler(Task? sourcesEnd = null) => new(
        new SourceLookup(_campaigns),
        new ReplayedSignals(_signals, sourcesEnd ?? Task.CompletedTask),
        _queries,
        new ChannelNotionSignals(_notionSignals.Reader),
        _notion);

    private static SourceDto SourceDtoFor(SourceKey source) => new(
        source.SourceId.ToString("D"),
        source.CampaignId.ToString("D"),
        "Sesión 3",
        SourceOriginDto.Paste,
        null,
        KnowledgeStatusDto.Occurred,
        null,
        SourceAvailabilityDto.Available,
        null,
        null,
        null,
        DateTimeOffset.UnixEpoch,
        DateTimeOffset.UnixEpoch);

    /// <summary>Plays a fixed list of signals for the requested campaign, then ends the stream once <paramref name="end"/> completes.</summary>
    private sealed class ReplayedSignals(IReadOnlyList<SourceSignal> signals, Task end) : ISourceEventStream
    {
        public async IAsyncEnumerable<SourceSignal> SubscribeAsync(Guid campaignId, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            foreach (var signal in signals.Where(signal => signal.Source.CampaignId == campaignId))
            {
                await Task.Yield();
                yield return signal;
            }

            await end.WaitAsync(cancellationToken);
        }
    }

    private sealed class ChannelNotionSignals(ChannelReader<NotionSyncSignal> signals) : INotionSyncEventStream
    {
        public IAsyncEnumerable<NotionSyncSignal> SubscribeAsync(Guid campaignId, CancellationToken cancellationToken) =>
            signals.ReadAllAsync(cancellationToken);
    }
}
