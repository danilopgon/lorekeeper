using Api.Modules.Sources.Domain;

namespace Api.Modules.Sources.Application.SyncNotion;

/// <summary>
/// Writes of Notion sync runs on the ADR-009 mechanism (`03`, NotionSyncRun). Every write for a claimed run checks its
/// claim id first and answers false when the claim was taken over, so a worker that lost its lease writes nothing.
/// </summary>
public interface INotionSyncRepository
{
    /// <summary>Fails runs whose last attempt crashed, then claims the next due run and starts its reading.</summary>
    Task<NotionSyncClaim> ClaimNextAsync(DateTimeOffset now, TimeSpan lease, int maxAttempts, CancellationToken cancellationToken);

    /// <summary>Deletes what an earlier attempt staged, since every attempt reads the tree again.</summary>
    Task<bool> StartReadingAsync(ClaimedNotionSyncRun run, CancellationToken cancellationToken);

    /// <summary>Stages a page read and records the counts, renewing the lease.</summary>
    Task<bool> StageAsync(ClaimedNotionSyncRun run, NotionStagedPage page, int pagesFound, int pagesRead, DateTimeOffset leaseExpiresAt, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Ends the reading: the run moves to applying with what the reading learnt.</summary>
    Task<bool> FinishReadingAsync(ClaimedNotionSyncRun run, NotionReadSummary summary, DateTimeOffset leaseExpiresAt, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Marks the run succeeded, deletes its staged pages and keeps the root's title for display.</summary>
    Task<bool> SucceedAsync(ClaimedNotionSyncRun run, string rootTitle, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Queues the run again at <paramref name="retryAt"/>, or fails it with <paramref name="errorCode"/> and deletes its staged pages.</summary>
    Task RecordFailureAsync(ClaimedNotionSyncRun run, DateTimeOffset? retryAt, string? errorCode, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <param name="Run">The claimed run, or null when none is due.</param>
/// <param name="Exhausted">The campaigns whose run was failed because its last attempt crashed.</param>
public sealed record NotionSyncClaim(ClaimedNotionSyncRun? Run, IReadOnlyList<Guid> Exhausted);

public sealed record ClaimedNotionSyncRun(Guid RunId, Guid ClaimId, Guid CampaignId, string RootPageId, int Attempts);

/// <param name="Warnings">The run's warnings so far, as JSON (`06`, <c>NotionSyncRunDto.warnings</c>).</param>
public sealed record NotionReadSummary(int PagesFound, int PagesRead, bool Incomplete, string Warnings);
