using System.Diagnostics;
using Api.Common;
using Api.Common.Ai;
using Api.Modules.State.Application;
using Api.Modules.State.Application.ProposeStateChanges;
using Api.Modules.State.Application.Proposing;
using Api.Modules.State.Application.StateEvents;
using Api.Modules.State.Domain;
using MediatR;
using Microsoft.Extensions.Options;

namespace Api.Modules.State.Infrastructure.Proposals;

/// <summary>Runs one claimed proposal run and records how it ended (`03`, StateProposalRun).</summary>
public sealed class StateProposalRunner(
    IServiceScopeFactory scopeFactory,
    IStateEvents events,
    IOptions<StateProposalOptions> options,
    TimeProvider timeProvider,
    ILogger<StateProposalRunner> logger)
{
    /// <summary>Returns false when no run was due.</summary>
    public async Task<bool> RunNextAsync(CancellationToken cancellationToken)
    {
        ProposalRunClaim claim;
        await using (var claimScope = scopeFactory.CreateAsyncScope())
        {
            var queue = claimScope.ServiceProvider.GetRequiredService<StateProposalRunQueue>();
            claim = await queue.ClaimNextAsync(timeProvider.GetUtcNow(), options.Value.Lease, options.Value.MaxAttempts, cancellationToken);
        }

        foreach (var exhausted in claim.Exhausted)
        {
            StateProposalTelemetry.Exhausted();
            events.Changed(exhausted.CampaignId, exhausted.SourceId);
        }

        if (claim.Run is not { } run)
        {
            return false;
        }

        events.Changed(run.CampaignId, run.SourceId);
        using var activity = StateProposalTelemetry.StartRun(run);
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<ISender>().Send(new ProposeStateChangesCommand(run), cancellationToken);
            if (result.IsSuccess)
            {
                StateProposalTelemetry.Finished(activity, result.Value == ProposeStateChangesOutcome.Completed ? "completed" : "discarded");
                logger.LogInformation("Proposal run {RunId} finished as {Outcome} after {Attempts} attempt(s).", run.RunId, result.Value, run.Attempts);
            }
            else
            {
                // Only the provider's error code is known here; its message never reaches logs or spans (`07`).
                await RecordFailureAsync(run, result.Error!.Code == AiErrors.Unavailable.Code, result.Error.Code, activity, cancellationToken);
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            await RecordFailureAsync(run, TransientFailure.Is(exception), exception.GetType().FullName!, activity, cancellationToken);
        }

        events.Changed(run.CampaignId, run.SourceId);
        return true;
    }

    private async Task RecordFailureAsync(
        ClaimedProposalRun run, bool transient, string errorType, Activity? activity, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        DateTimeOffset? retryAt = transient && run.Attempts < options.Value.MaxAttempts
            ? now + options.Value.RetryBaseDelay * Math.Pow(2, run.Attempts - 1)
            : null;
        var errorCode = retryAt is not null ? null : transient ? StateProposalRun.UnavailableCode : StateProposalRun.FailedCode;
        StateProposalTelemetry.Failed(activity, errorType, retried: retryAt is not null);
        logger.LogWarning(
            "Proposal run {RunId} failed on attempt {Attempts} with {ErrorType}; next attempt {RetryAt} {ErrorCode}.",
            run.RunId,
            run.Attempts,
            errorType,
            retryAt,
            errorCode);

        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<StateProposalRunQueue>().RecordFailureAsync(run, retryAt, errorCode, now, cancellationToken);
    }
}
