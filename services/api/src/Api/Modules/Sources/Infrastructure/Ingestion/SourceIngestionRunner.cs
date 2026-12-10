using System.Net.Sockets;
using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.ProcessSourceVersion;
using Api.Modules.Sources.Application.SourceEvents;
using Api.Modules.Sources.Domain;
using MediatR;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Api.Modules.Sources.Infrastructure.Ingestion;

public sealed class SourceIngestionOptions
{
    public const string SectionName = "Sources:Ingestion";

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);
    public TimeSpan Lease { get; set; } = TimeSpan.FromMinutes(5);
    public int MaxAttempts { get; set; } = IngestionRetryPolicy.Default.MaxAttempts;
    public TimeSpan RetryBaseDelay { get; set; } = IngestionRetryPolicy.Default.BaseDelay;

    public IngestionRetryPolicy RetryPolicy => new(MaxAttempts, RetryBaseDelay);
}

public sealed class SourceIngestionRunner(
    IServiceScopeFactory scopeFactory,
    ISourceEvents events,
    IOptions<SourceIngestionOptions> options,
    TimeProvider timeProvider,
    ILogger<SourceIngestionRunner> logger)
{
    public async Task<bool> RunNextAsync(CancellationToken cancellationToken)
    {
        IngestionClaim claim;
        await using (var claimScope = scopeFactory.CreateAsyncScope())
        {
            var queue = claimScope.ServiceProvider.GetRequiredService<IngestionJobQueue>();
            claim = await queue.ClaimNextAsync(timeProvider.GetUtcNow(), options.Value.Lease, options.Value.MaxAttempts, cancellationToken);
        }

        foreach (var exhausted in claim.Exhausted)
        {
            IngestionTelemetry.Exhausted();
            events.Changed(exhausted);
        }

        if (claim.Job is not { } job)
        {
            return false;
        }

        var source = new SourceKey(job.CampaignId, job.SourceId);
        events.Changed(source);

        using var activity = IngestionTelemetry.StartJob(job.JobId, job.CampaignId, job.SourceId, job.Attempts);
        var started = timeProvider.GetTimestamp();
        try
        {
            await using var processScope = scopeFactory.CreateAsyncScope();
            var sender = processScope.ServiceProvider.GetRequiredService<ISender>();
            var outcome = (await sender.Send(new ProcessSourceVersionCommand(job), cancellationToken)).Value;
            IngestionTelemetry.Finished(activity, outcome, timeProvider.GetElapsedTime(started));
            logger.LogInformation("Ingestion job {JobId} finished as {Outcome} after {Attempts} attempt(s).", job.JobId, outcome, job.Attempts);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            var outcome = IsTransient(exception)
                ? options.Value.RetryPolicy.AfterTransientFailure(job.Attempts, timeProvider.GetUtcNow())
                : IngestionRetryPolicy.AfterUnexpectedFailure();
            IngestionTelemetry.Failed(
                activity, exception, outcome.State != IngestionJobState.Failed, outcome.ErrorCode, timeProvider.GetElapsedTime(started));

            logger.LogWarning(
                "Ingestion job {JobId} failed on attempt {Attempts} with {ExceptionType}; next state {State} {ErrorCode}.",
                job.JobId,
                job.Attempts,
                exception.GetType().Name,
                outcome.State,
                outcome.ErrorCode);

            await using var failureScope = scopeFactory.CreateAsyncScope();
            var queue = failureScope.ServiceProvider.GetRequiredService<IngestionJobQueue>();
            if (await queue.RecordFailureAsync(job, outcome, timeProvider.GetUtcNow(), cancellationToken))
            {
                events.Changed(source);
            }
        }

        return true;
    }

    public static bool IsTransient(Exception exception) => exception switch
    {
        NpgsqlException { IsTransient: true } => true,
        TimeoutException or SocketException or HttpRequestException => true,
        _ when exception.InnerException is not null => IsTransient(exception.InnerException),
        _ => false
    };
}
