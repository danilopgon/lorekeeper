using Api.Modules.Sources.Application.Notion;
using Api.Modules.Sources.Application.SourceEvents;
using Api.SharedKernel;
using MediatR;
using Microsoft.Extensions.Options;

namespace Api.Modules.Sources.Application.SyncNotion;

/// <summary>
/// One attempt of a claimed sync run (`03`, NotionSyncRun): reads the root's tree, staging each page as it is read, then
/// applies the staged pages to Sources (<see cref="NotionSyncApplier"/>) in the same attempt, since the containers it
/// could not list are known only while it runs.
/// </summary>
public sealed class SyncNotionRootHandler(
    NotionTreeReader reader,
    INotionSyncRepository runs,
    NotionSyncApplier applier,
    INotionSyncEvents events,
    IOptions<NotionSyncOptions> options,
    TimeProvider timeProvider) : IRequestHandler<SyncNotionRootCommand, Result<NotionSyncOutcome>>
{
    public async Task<Result<NotionSyncOutcome>> Handle(SyncNotionRootCommand command, CancellationToken cancellationToken)
    {
        var run = command.Run;
        if (!await runs.StartReadingAsync(run, cancellationToken))
        {
            return NotionSyncOutcome.LostClaim;
        }

        events.Changed(run.CampaignId);
        Result<NotionTree> tree;
        try
        {
            tree = await reader.ReadAsync(run.RootPageId, options.Value.MaxPages, async (page, progress, token) =>
            {
                var now = timeProvider.GetUtcNow();
                var staged = NotionStaging.Stage(run.RunId, run.CampaignId, progress.PagesRead, page);
                if (!await runs.StageAsync(run, staged, progress.PagesFound, progress.PagesRead, now + options.Value.Sync.Lease, now, token))
                {
                    throw new NotionClaimLostException();
                }

                events.Changed(run.CampaignId);
            }, cancellationToken);
        }
        catch (NotionClaimLostException)
        {
            return NotionSyncOutcome.LostClaim;
        }

        if (!tree.IsSuccess)
        {
            return PublicError(tree.Error!);
        }

        var finished = timeProvider.GetUtcNow();
        var rootWarnings = tree.Value.RootWarnings.Select(kind => new NotionSyncWarning(run.RootPageId, tree.Value.RootTitle, kind)).ToList();
        var summary = new NotionReadSummary(tree.Value.PagesRead, tree.Value.PagesRead, tree.Value.Incomplete, NotionStaging.SerializeWarnings(rootWarnings));
        if (!await runs.FinishReadingAsync(run, summary, finished + options.Value.Sync.Lease, finished, cancellationToken))
        {
            return NotionSyncOutcome.LostClaim;
        }

        events.Changed(run.CampaignId);

        if (!await applier.ApplyAsync(run, tree.Value, rootWarnings, cancellationToken))
        {
            return NotionSyncOutcome.LostClaim;
        }

        return await runs.SucceedAsync(run, tree.Value.RootTitle, timeProvider.GetUtcNow(), cancellationToken)
            ? NotionSyncOutcome.Completed
            : NotionSyncOutcome.LostClaim;
    }

    /// <summary>The run's public error code (`06`, <c>NotionSyncRunDto.errorCode</c>); unavailable is retried by the runner.</summary>
    private static Error PublicError(Error error) =>
        error == NotionErrors.Unavailable || error == NotionErrors.Unauthorized
            || error == NotionSyncErrors.RootNotAccessible || error == NotionSyncErrors.RootTooLarge
            ? error
            : NotionErrors.Failed;

    private sealed class NotionClaimLostException : Exception;
}

public sealed record SyncNotionRootCommand(ClaimedNotionSyncRun Run) : IRequest<Result<NotionSyncOutcome>>;

public enum NotionSyncOutcome
{
    Completed,

    /// <summary>Another worker took the run over; this one stopped without writing.</summary>
    LostClaim
}
