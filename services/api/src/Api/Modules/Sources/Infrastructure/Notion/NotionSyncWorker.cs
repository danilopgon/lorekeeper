using Api.Common.Hosting;
using Api.Modules.Sources.Application.SyncNotion;
using Microsoft.Extensions.Options;

namespace Api.Modules.Sources.Infrastructure.Notion;

/// <summary>Runs queued Notion syncs one at a time, so they share the installation's Notion rate (`06`).</summary>
public sealed class NotionSyncWorker(
    NotionSyncRunner runner,
    IOptions<NotionSyncOptions> options,
    TimeProvider timeProvider,
    ILogger<NotionSyncWorker> logger) : BackgroundService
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
                logger.LogError(exception, "A Notion sync run could not be claimed or recorded.");
                processed = false;
            }

            if (!processed)
            {
                await Task.Delay(options.Value.Sync.PollInterval, timeProvider, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }
}
