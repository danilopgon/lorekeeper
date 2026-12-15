using Api.Common.Hosting;
using Api.Modules.State.Application;
using Microsoft.Extensions.Options;

namespace Api.Modules.State.Infrastructure.Proposals;

/// <summary>Runs queued proposal runs one at a time, so they never compete with each other for the chat model.</summary>
public sealed class StateProposalWorker(
    StateProposalRunner runner,
    IOptions<StateProposalOptions> options,
    TimeProvider timeProvider,
    ILogger<StateProposalWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (OpenApiGeneration.IsRunning)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            bool processed;
            try
            {
                processed = await runner.RunNextAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(exception, "A proposal run could not be claimed or recorded.");
                processed = false;
            }

            if (!processed)
            {
                await Task.Delay(options.Value.PollInterval, timeProvider, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }
}
