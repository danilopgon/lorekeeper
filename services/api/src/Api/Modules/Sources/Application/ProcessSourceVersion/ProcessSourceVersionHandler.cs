using Api.Modules.Sources.Application.SourceEvents;
using Api.Modules.Sources.Domain;
using Api.Modules.Sources.Domain.Chunking;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.Sources.Application.ProcessSourceVersion;

public sealed class ProcessSourceVersionHandler(ISourceRepository sources, ISourceEvents events, TimeProvider timeProvider)
    : IRequestHandler<ProcessSourceVersionCommand, Result<ProcessSourceVersionOutcome>>
{
    public async Task<Result<ProcessSourceVersionOutcome>> Handle(ProcessSourceVersionCommand command, CancellationToken cancellationToken)
    {
        var claim = command.Job;
        var work = await sources.GetProcessingWorkAsync(claim.CampaignId, claim.JobId, cancellationToken);
        if (work is null)
        {
            return ProcessSourceVersionOutcome.Discarded;
        }

        if (work.Source.IsRemoved || !claim.Owns(work.Job))
        {
            await sources.ReleaseAsync(cancellationToken);
            return ProcessSourceVersionOutcome.Discarded;
        }

        var text = work.Version.OriginalText;
        var drafts = SourceFormats.ForVersion(work.Version) == SourceFormat.Markdown
            ? MarkdownChunker.Chunk(text)
            : PlainTextChunker.Chunk(text);
        var chunks = drafts.Select(draft => SourceChunk.Create(work.Version, draft));
        sources.ReplaceChunks(work, chunks);

        var supersededVersionId = work.Source.PublishedVersionId;
        var now = timeProvider.GetUtcNow();
        work.Source.Publish(work.Version, now);
        work.Job.Succeed(now);
        sources.AddJob(SourceIngestionJob.CreateEmbedding(work.Version, now));
        if (supersededVersionId is { } superseded && superseded != work.Version.Id)
        {
            sources.DeleteVersion(work.Source.CampaignId, superseded);
        }

        if (await sources.SaveChangesAsync(cancellationToken) != SourceSaveOutcome.Saved)
        {
            return ProcessSourceVersionOutcome.Discarded;
        }

        events.Changed(new SourceKey(work.Source.CampaignId, work.Source.Id));
        return ProcessSourceVersionOutcome.Published;
    }

}

public sealed record ProcessSourceVersionCommand(ClaimedIngestionJob Job) : IRequest<Result<ProcessSourceVersionOutcome>>;

public sealed record ClaimedIngestionJob(
    Guid JobId,
    Guid CampaignId,
    Guid SourceId,
    Guid SourceVersionId,
    int Attempts,
    DateTimeOffset LeaseExpiresAt,
    IngestionJobKind Kind = IngestionJobKind.Process)
{
    /// <summary>
    /// A worker whose lease expired and was reclaimed must not touch the job's later attempt or its publication.
    /// The lease is compared too because a manual retry restarts the attempt count.
    /// </summary>
    public bool Owns(SourceIngestionJob job) =>
        job.Id == JobId && job.State == IngestionJobState.Processing && job.Attempts == Attempts && job.LeaseExpiresAt == LeaseExpiresAt;
}

public enum ProcessSourceVersionOutcome
{
    Published,
    Embedded,
    Discarded
}
