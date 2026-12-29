using Api.Common;
using Api.Modules.Sources.Application.Notion;
using Api.Modules.Sources.Application.SourceEvents;
using Api.Modules.Sources.Application.SyncNotion;
using Api.Modules.Sources.Domain;
using MediatR;
using Microsoft.Extensions.Options;

namespace Api.Modules.Sources.Infrastructure.Notion;

/// <summary>Runs one claimed sync run and records how it ended (`03`, NotionSyncRun).</summary>
public sealed class NotionSyncRunner(
    IServiceScopeFactory scopeFactory,
    IOptions<NotionSyncOptions> options,
    INotionSyncEvents events,
    TimeProvider timeProvider,
    ILogger<NotionSyncRunner> logger)
{
    /// <summary>Returns false when no run was due.</summary>
    public async Task<bool> RunNextAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value.Sync;
        NotionSyncClaim claim;
        await using (var claimScope = scopeFactory.CreateAsyncScope())
        {
            var runs = claimScope.ServiceProvider.GetRequiredService<INotionSyncRepository>();
            claim = await runs.ClaimNextAsync(timeProvider.GetUtcNow(), settings.Lease, settings.MaxAttempts, cancellationToken);
        }

        foreach (var campaignId in claim.Exhausted)
        {
            logger.LogWarning("A Notion sync run of campaign {CampaignId} crashed on its last attempt and failed.", campaignId);
            events.Changed(campaignId);
        }

        if (claim.Run is not { } run)
        {
            return false;
        }

        events.Changed(run.CampaignId);

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<ISender>().Send(new SyncNotionRootCommand(run), cancellationToken);
            if (result.IsSuccess)
            {
                logger.LogInformation("Notion sync run {RunId} finished as {Outcome} after {Attempts} attempt(s).", run.RunId, result.Value, run.Attempts);
            }
            else
            {
                // Only the public code is known here; nothing Notion returned reaches logs (`07`).
                var code = result.Error!.Code;
                await RecordFailureAsync(run, transient: code == NotionErrors.Unavailable.Code, code, code, cancellationToken);
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // A database failure is retried, but it is not Notion's: once the retries run out it is notion_sync_failed (`06`).
            await RecordFailureAsync(run, TransientFailure.Is(exception), NotionSyncRun.FailedCode, exception.GetType().FullName!, cancellationToken);
        }
        finally
        {
            // Succeeded, failed, queued again or taken over: whatever the attempt committed last is announced.
            events.Changed(run.CampaignId);
        }

        return true;
    }

    private async Task RecordFailureAsync(ClaimedNotionSyncRun run, bool transient, string errorCode, string errorType, CancellationToken cancellationToken)
    {
        var settings = options.Value.Sync;
        var now = timeProvider.GetUtcNow();
        DateTimeOffset? retryAt = transient && run.Attempts < settings.MaxAttempts
            ? now + settings.RetryBaseDelay * Math.Pow(2, run.Attempts - 1)
            : null;
        var finalCode = retryAt is null ? errorCode : null;
        logger.LogWarning(
            "Notion sync run {RunId} failed on attempt {Attempts} with {ErrorType}; next attempt {RetryAt} {ErrorCode}.",
            run.RunId,
            run.Attempts,
            errorType,
            retryAt,
            finalCode);

        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<INotionSyncRepository>().RecordFailureAsync(run, retryAt, finalCode, now, cancellationToken);
    }
}
