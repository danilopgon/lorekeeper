using System.Diagnostics;
using Api.Modules.Sources.Application;
using Api.Modules.Sources.Infrastructure.Events;
using Api.Modules.State.Application.Proposing;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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
        var activities = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == StateProposalTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activities.Add
        };
        ActivitySource.AddActivityListener(listener);
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");

        await _api.PublishAsync(campaignId, "Mirela murió.");

        await WaitForProposalsAsync(1);
        var run = activities.Single(activity => (Guid)activity.GetTagItem("lorekeeper.campaign.id")! == Guid.Parse(campaignId));
        run.GetTagItem("lorekeeper.run.outcome").Should().Be("completed");
        run.Tags.Select(tag => tag.Value).Should().NotContain(value => value != null && value.Contains("Mirela", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnObserverThatFellBehindCatchesUpWithWhatItMissed()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        var hub = _api.Sources.Services.GetRequiredService<SourceEventHub>();

        // Many signals at once overflow the observer's buffer, so the hub drops its subscription.
        for (var index = 0; index < SourceEventHub.SubscriberCapacity * 4; index++)
        {
            hub.Changed(new SourceKey(Guid.Parse(campaignId), Guid.NewGuid()));
        }

        await _api.PublishAsync(campaignId, "Mirela murió.");

        await WaitForProposalsAsync(1);
    }

    private async Task WaitForProposalsAsync(int count)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        while (await _api.QueryAsync(db => db.Proposals.CountAsync()) < count)
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("The published source never proposed anything.");
            }

            await Task.Delay(50);
        }
    }
}
