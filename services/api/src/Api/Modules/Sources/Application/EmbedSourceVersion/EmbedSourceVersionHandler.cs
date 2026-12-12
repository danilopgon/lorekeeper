using Api.Common.Ai;
using Api.Modules.Sources.Application.ProcessSourceVersion;
using Api.Modules.Sources.Application.SourceEvents;
using Api.Modules.Sources.Domain;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.Sources.Application.EmbedSourceVersion;

/// <summary>
/// Embeds the chunks of a published version (`05`, Vector retrieval). The provider is called without the source lock;
/// the vectors are stored only if the version is still published and the claim still current when the lock is taken.
/// </summary>
public sealed class EmbedSourceVersionHandler(
    ISourceRepository sources,
    IEmbeddingGenerator embeddings,
    ISourceEvents events,
    TimeProvider timeProvider) : IRequestHandler<EmbedSourceVersionCommand, Result<ProcessSourceVersionOutcome>>
{
    public const int BatchSize = 32;

    public async Task<Result<ProcessSourceVersionOutcome>> Handle(EmbedSourceVersionCommand command, CancellationToken cancellationToken)
    {
        var claim = command.Job;
        var work = await sources.GetEmbeddingWorkAsync(claim.CampaignId, claim.JobId, cancellationToken);
        if (work is null)
        {
            return ProcessSourceVersionOutcome.Discarded;
        }

        var stored = new List<SourceChunkEmbedding>(work.Chunks.Count);
        foreach (var batch in work.Chunks.Chunk(BatchSize))
        {
            var generated = await embeddings.GenerateAsync([.. batch.Select(chunk => chunk.Text)], cancellationToken);
            if (!generated.IsSuccess)
            {
                return generated.Error!;
            }

            stored.AddRange(batch.Zip(generated.Value.Vectors, (chunk, vector) => SourceChunkEmbedding.Create(chunk, generated.Value.Model, vector)));
        }

        var target = await sources.LockEmbeddingTargetAsync(claim.CampaignId, work.SourceId, claim.JobId, cancellationToken);
        if (target is null)
        {
            return ProcessSourceVersionOutcome.Discarded;
        }

        if (target.Source.PublishedVersionId != work.VersionId || !claim.Owns(target.Job))
        {
            await sources.ReleaseAsync(cancellationToken);
            return ProcessSourceVersionOutcome.Discarded;
        }

        await sources.ReplaceEmbeddingsAsync(work.VersionId, stored, cancellationToken);
        target.Job.Succeed(timeProvider.GetUtcNow());
        if (await sources.SaveChangesAsync(cancellationToken) != SourceSaveOutcome.Saved)
        {
            return ProcessSourceVersionOutcome.Discarded;
        }

        events.Changed(new SourceKey(target.Source.CampaignId, target.Source.Id));
        return ProcessSourceVersionOutcome.Embedded;
    }
}

public sealed record EmbedSourceVersionCommand(ClaimedIngestionJob Job) : IRequest<Result<ProcessSourceVersionOutcome>>;
