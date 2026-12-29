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

    /// <summary>The pages the run staged, without their bodies, in the order read.</summary>
    Task<IReadOnlyList<NotionStagedTitle>> StagedTitlesAsync(ClaimedNotionSyncRun run, CancellationToken cancellationToken);

    /// <summary>One staged page, read without tracking; null when the run no longer has it.</summary>
    Task<NotionStagedPage?> StagedPageAsync(ClaimedNotionSyncRun run, int ordinal, CancellationToken cancellationToken);

    /// <summary>The campaign's links between Notion pages and sources, read without tracking.</summary>
    Task<IReadOnlyList<NotionSourcePage>> LinksAsync(Guid campaignId, CancellationToken cancellationToken);

    /// <summary>
    /// One link as it stands now, tracked in the Sources unit of work, so that changes to it save with
    /// <see cref="Application.ISourceRepository.SaveChangesAsync"/>. Read it inside the page's transaction, after the
    /// source lock: the operator's edits and exclusions hold the same lock, so none is lost.
    /// </summary>
    Task<NotionSourcePage?> LinkAsync(Guid campaignId, string notionPageId, CancellationToken cancellationToken);

    /// <summary>Adds a link in the Sources unit of work; <see cref="Application.ISourceRepository.SaveChangesAsync"/> saves it.</summary>
    void AddLink(NotionSourcePage link);

    /// <summary>Deletes a tracked link in the Sources unit of work; <see cref="Application.ISourceRepository.SaveChangesAsync"/> saves it.</summary>
    void DeleteLink(NotionSourcePage link);

    /// <summary>
    /// Records the applying's counts and warnings so far and renews the lease. Run inside the Sources transaction of the
    /// page it counts, it commits with that page's writes, so a run that lost its claim changes no source.
    /// </summary>
    Task<bool> RecordAppliedAsync(ClaimedNotionSyncRun run, NotionApplySummary summary, DateTimeOffset leaseExpiresAt, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Marks the run succeeded, deletes its staged pages and keeps the root's title for display.</summary>
    Task<bool> SucceedAsync(ClaimedNotionSyncRun run, string rootTitle, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Queues the run again at <paramref name="retryAt"/>, or fails it with <paramref name="errorCode"/> and deletes its staged pages.</summary>
    Task RecordFailureAsync(ClaimedNotionSyncRun run, DateTimeOffset? retryAt, string? errorCode, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <param name="Run">The claimed run, or null when none is due.</param>
/// <param name="Exhausted">The campaigns whose run was failed because its last attempt crashed.</param>
public sealed record NotionSyncClaim(ClaimedNotionSyncRun? Run, IReadOnlyList<Guid> Exhausted);

public sealed record ClaimedNotionSyncRun(Guid RunId, Guid ClaimId, Guid CampaignId, string RootPageId, int Attempts);

public sealed record NotionStagedTitle(string NotionPageId, int Ordinal, string NotionTitle);

/// <param name="Warnings">The run's warnings so far, as JSON (`06`, <c>NotionSyncRunDto.warnings</c>).</param>
public sealed record NotionApplySummary(int Created, int Updated, int Unchanged, int Removed, int Excluded, int Empty, string Warnings);

/// <param name="Warnings">The run's warnings so far, as JSON (`06`, <c>NotionSyncRunDto.warnings</c>).</param>
public sealed record NotionReadSummary(int PagesFound, int PagesRead, bool Incomplete, string Warnings);
