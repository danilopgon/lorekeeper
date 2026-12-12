using Api.Modules.Sources.Domain;
using Microsoft.Extensions.Options;

namespace Api.Modules.Sources.Infrastructure.Ingestion;

/// <summary>
/// Runs the ingestion queue in two lanes, processing and embedding, each in its own loop, so a slow or failing AI
/// provider never delays a note becoming available (`05`, Vector retrieval).
/// </summary>
public sealed class SourceIngestionWorker(
    SourceIngestionRunner runner,
    IOptions<SourceIngestionOptions> options,
    TimeProvider timeProvider,
    ILogger<SourceIngestionWorker> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(Enum.GetValues<IngestionJobKind>().Select(lane => RunLaneAsync(lane, stoppingToken)));

    private async Task RunLaneAsync(IngestionJobKind lane, CancellationToken stoppingToken)
    {
        // Leaves the host's start-up path before the first claim, so both lanes start together.
        await Task.Yield();
        while (!stoppingToken.IsCancellationRequested)
        {
            bool processed;
            try
            {
                processed = await runner.RunNextAsync(lane, stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(exception, "The {Lane} ingestion lane could not claim or record a job.", lane);
                processed = false;
            }

            if (!processed)
            {
                try
                {
                    await Task.Delay(options.Value.PollInterval, timeProvider, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }
}
