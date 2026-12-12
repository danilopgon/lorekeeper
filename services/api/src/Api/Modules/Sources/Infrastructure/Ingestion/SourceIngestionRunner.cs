using System.Net.Sockets;
using Api.Common.Ai;
using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.EmbedSourceVersion;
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
    /// <summary>Runs the next due job of one lane; each lane has its own worker, so embeddings never delay processing.</summary>
    public async Task<bool> RunNextAsync(IngestionJobKind lane, CancellationToken cancellationToken)
    {
        IngestionClaim claim;
        await using (var claimScope = scopeFactory.CreateAsyncScope())
        {
            var queue = claimScope.ServiceProvider.GetRequiredService<IngestionJobQueue>();
            claim = await queue.ClaimNextAsync(timeProvider.GetUtcNow(), options.Value.Lease, options.Value.MaxAttempts, lane, cancellationToken);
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

        using var activity = IngestionTelemetry.StartJob(job.JobId, job.CampaignId, job.SourceId, job.Attempts, job.Kind);
        var started = timeProvider.GetTimestamp();
        try
        {
            await using var processScope = scopeFactory.CreateAsyncScope();
            var sender = processScope.ServiceProvider.GetRequiredService<ISender>();
            var result = job.Kind == IngestionJobKind.Embed
                ? await sender.Send(new EmbedSourceVersionCommand(job), cancellationToken)
                : await sender.Send(new ProcessSourceVersionCommand(job), cancellationToken);
            if (result.IsSuccess)
            {
                IngestionTelemetry.Finished(activity, result.Value, timeProvider.GetElapsedTime(started));
                logger.LogInformation("Ingestion job {JobId} finished as {Outcome} after {Attempts} attempt(s).", job.JobId, result.Value, job.Attempts);
            }
            else
            {
                // Only the provider's error code is known here; its message never reaches logs or spans (`07`).
                var outcome = result.Error!.Code == AiErrors.Unavailable.Code
                    ? options.Value.RetryPolicy.AfterTransientFailure(job.Attempts, timeProvider.GetUtcNow(), job.Kind)
                    : IngestionRetryPolicy.AfterUnexpectedFailure(job.Kind);
                await RecordFailureAsync(job, source, outcome, result.Error.Code, activity, started, cancellationToken);
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            var outcome = IsTransient(exception)
                ? options.Value.RetryPolicy.AfterTransientFailure(job.Attempts, timeProvider.GetUtcNow(), job.Kind)
                : IngestionRetryPolicy.AfterUnexpectedFailure(job.Kind);
            await RecordFailureAsync(job, source, outcome, exception.GetType().FullName!, activity, started, cancellationToken);
        }

        return true;
    }

    private async Task RecordFailureAsync(
        ClaimedIngestionJob job,
        SourceKey source,
        IngestionFailureOutcome outcome,
        string errorType,
        System.Diagnostics.Activity? activity,
        long started,
        CancellationToken cancellationToken)
    {
        IngestionTelemetry.Failed(activity, errorType, outcome.State != IngestionJobState.Failed, outcome.ErrorCode, timeProvider.GetElapsedTime(started));
        logger.LogWarning(
            "Ingestion job {JobId} ({Kind}) failed on attempt {Attempts} with {ErrorType}; next state {State} {ErrorCode}.",
            job.JobId,
            job.Kind,
            job.Attempts,
            errorType,
            outcome.State,
            outcome.ErrorCode);

        await using var failureScope = scopeFactory.CreateAsyncScope();
        var queue = failureScope.ServiceProvider.GetRequiredService<IngestionJobQueue>();
        if (await queue.RecordFailureAsync(job, outcome, timeProvider.GetUtcNow(), cancellationToken))
        {
            events.Changed(source);
        }
    }

    public static bool IsTransient(Exception exception) => exception switch
    {
        NpgsqlException { IsTransient: true } => true,
        TimeoutException or SocketException or HttpRequestException => true,
        _ when exception.InnerException is not null => IsTransient(exception.InnerException),
        _ => false
    };
}
