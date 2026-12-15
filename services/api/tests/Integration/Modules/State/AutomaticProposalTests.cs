using System.Diagnostics;
using System.Threading.Channels;
using Api.Common.Events;
using Api.Modules.Sources.Application.SourceEvents;
using Api.Modules.State.Application.Proposing;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Integration.Modules.State;

/// <summary>State's own worker and observer, from a publication to its proposals.</summary>
public sealed class AutomaticProposalTests : IAsyncLifetime
{
    private StateApi _api = null!;

    public async Task InitializeAsync() => _api = await StateApi.StartAsync(automatic: true);

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task PublishingAPlayedSourceProposesOnItsOwnAndATraceCarriesNoContent()
    {
        // The run's span ends after its proposals are committed, so the test waits for the span itself.
        var stopped = Channel.CreateUnbounded<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == StateProposalTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => stopped.Writer.TryWrite(activity)
        };
        ActivitySource.AddActivityListener(listener);
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");

        await _api.PublishAsync(campaignId, "Mirela murió.");

        await WaitForProposalsAsync(1);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var run = await stopped.Reader.ReadAllAsync(timeout.Token)
            .FirstAsync(activity => (Guid)activity.GetTagItem("lorekeeper.campaign.id")! == Guid.Parse(campaignId), timeout.Token);
        run.GetTagItem("lorekeeper.run.outcome").Should().Be("completed");
        run.Tags.Select(tag => tag.Value).Should().NotContain(value => value != null && value.Contains("Mirela", StringComparison.Ordinal));
    }

    [Fact]
    public async Task APublicationWhoseSignalWasLostIsCaughtUpWhenTheSubscriptionEnds()
    {
        var changes = new SilentSourceChanges();
        await using var api = await StateApi.StartAsync(
            automatic: true, services => services.Replace(ServiceDescriptor.Singleton<ISourceChanges>(changes)));
        var campaignId = await api.CreateCampaignAsync("Corona de Ceniza");
        await api.PublishAsync(campaignId, "Mirela murió.");

        changes.DropSubscriber();

        await WaitForProposalsAsync(1, api);
    }

    private async Task WaitForProposalsAsync(int count, StateApi? api = null)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        while (await (api ?? _api).QueryAsync(db => db.Proposals.CountAsync()) < count)
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("The published source never proposed anything.");
            }

            await Task.Delay(50);
        }
    }

    /// <summary>Subscriptions that never carry a signal, so only reading the published sources again can find one.</summary>
    private sealed class SilentSourceChanges : ISourceChanges
    {
        private volatile Channel<SourceSignal>? _current;

        public ISignalSubscription<SourceSignal> SubscribeToAll()
        {
            var channel = Channel.CreateUnbounded<SourceSignal>();
            _current = channel;
            return new Subscription(channel.Reader);
        }

        public void DropSubscriber() => _current?.Writer.TryComplete();

        private sealed record Subscription(ChannelReader<SourceSignal> Signals) : ISignalSubscription<SourceSignal>
        {
            public void Dispose()
            {
            }
        }
    }
}
