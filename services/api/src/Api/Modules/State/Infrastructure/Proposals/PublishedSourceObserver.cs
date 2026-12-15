using Api.Common.Hosting;
using Api.Modules.Sources.Application.SourceEvents;
using Api.Modules.State.Application;
using Api.Modules.State.Application.ObservePublishedSources;
using MediatR;
using Microsoft.Extensions.Options;

namespace Api.Modules.State.Infrastructure.Proposals;

/// <summary>
/// Follows source changes to queue automatic runs (`03`, StateProposalRun). It subscribes first and then reconciles, so
/// nothing published in between is lost, and does both again whenever the subscription ends or a signal fails.
/// </summary>
public sealed class PublishedSourceObserver(
    ISourceChanges sources,
    IServiceScopeFactory scopeFactory,
    IOptions<StateProposalOptions> options,
    TimeProvider timeProvider,
    ILogger<PublishedSourceObserver> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (OpenApiGeneration.IsRunning)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await FollowAsync(stoppingToken);
                logger.LogWarning("State fell behind the source changes; it reads the published sources again.");
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(exception, "State could not follow the source changes; it reads the published sources again after a pause.");
                await Task.Delay(options.Value.ResubscribeDelay, timeProvider, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    /// <summary>Returns when the subscription was dropped for falling behind.</summary>
    private async Task FollowAsync(CancellationToken cancellationToken)
    {
        using var subscription = sources.SubscribeToAll();
        await SendAsync(new ReconcilePublishedSourcesCommand(), cancellationToken);
        await foreach (var signal in subscription.Signals.ReadAllAsync(cancellationToken))
        {
            if (!signal.IsRemoval)
            {
                await SendAsync(new ObservePublishedSourceCommand(signal.Source.CampaignId, signal.Source.SourceId), cancellationToken);
            }
        }
    }

    private async Task SendAsync(IBaseRequest command, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ISender>().Send(command, cancellationToken);
    }
}
