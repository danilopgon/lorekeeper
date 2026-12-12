using Api.Common.Ai;
using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.EmbedSourceVersion;
using Api.Modules.Sources.Application.ProcessSourceVersion;
using Api.Modules.Sources.Application.SourceEvents;
using Api.Modules.Sources.Domain;
using Api.SharedKernel;
using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace Unit.Modules.Sources.Application;

public sealed class EmbedSourceVersionHandlerTests
{
    private static readonly Guid CampaignId = Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7");
    private static readonly DateTimeOffset Lease = new(2026, 12, 11, 12, 5, 0, TimeSpan.Zero);

    private readonly ISourceRepository _repository = Substitute.For<ISourceRepository>();
    private readonly IEmbeddingGenerator _embeddings = Substitute.For<IEmbeddingGenerator>();
    private readonly ISourceEvents _events = Substitute.For<ISourceEvents>();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero));
    private readonly List<IReadOnlyList<string>> _batches = [];

    public EmbedSourceVersionHandlerTests()
    {
        _repository.SaveChangesAsync(Arg.Any<CancellationToken>()).Returns(SourceSaveOutcome.Saved);
        _embeddings.GenerateAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var texts = call.Arg<IReadOnlyList<string>>();
            _batches.Add(texts);
            return Task.FromResult<Result<Embeddings>>(new Embeddings("bge-m3", 2, [.. texts.Select(_ => new ReadOnlyMemory<float>([1f, 0f]))]));
        });
    }

    [Fact]
    public async Task EmbedsEveryChunkInBatchesAndStoresTheVectorsWithTheirModel()
    {
        var target = PublishedTarget(chunkCount: 33);
        IReadOnlyList<SourceChunkEmbedding>? stored = null;
        await _repository.ReplaceEmbeddingsAsync(target.Version.Id, Arg.Do<IReadOnlyList<SourceChunkEmbedding>>(list => stored = list), Arg.Any<CancellationToken>());

        var outcome = await Embed(target.Job);

        outcome.Value.Should().Be(ProcessSourceVersionOutcome.Embedded);
        _batches.Select(batch => batch.Count).Should().Equal(32, 1);
        _batches.SelectMany(batch => batch).Should().Equal(target.Chunks.Select(chunk => chunk.Text));
        stored!.Select(embedding => embedding.ChunkId).Should().Equal(target.Chunks.Select(chunk => chunk.Id));
        stored.Should().AllSatisfy(embedding =>
        {
            embedding.Model.Should().Be("bge-m3");
            embedding.CampaignId.Should().Be(CampaignId);
            embedding.Dimensions.Should().Be(2);
        });
        target.Job.State.Should().Be(IngestionJobState.Succeeded);
        _events.Received(1).Changed(new SourceKey(CampaignId, target.Source.Id));
    }

    [Fact]
    public async Task AProviderFailureIsReturnedWithoutTakingTheLockOrStoringAnything()
    {
        var target = PublishedTarget(chunkCount: 2);
        _embeddings.GenerateAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Result<Embeddings>>(AiErrors.Unavailable));

        var outcome = await Embed(target.Job);

        outcome.Error.Should().Be(AiErrors.Unavailable);
        await _repository.DidNotReceiveWithAnyArgs().LockEmbeddingTargetAsync(default, default, default, default);
        await _repository.DidNotReceiveWithAnyArgs().ReplaceEmbeddingsAsync(default, default!, default);
        target.Job.State.Should().Be(IngestionJobState.Processing);
    }

    [Fact]
    public async Task WorkForAVersionThatIsNoLongerPublishedIsDiscarded()
    {
        var target = PublishedTarget(chunkCount: 1);
        var newer = SourceVersion.Create(target.Source, SourceText.Create("Otra").Value, null, _time.GetUtcNow());
        target.Source.Publish(newer, _time.GetUtcNow());

        var outcome = await Embed(target.Job);

        outcome.Value.Should().Be(ProcessSourceVersionOutcome.Discarded);
        await _repository.Received(1).ReleaseAsync(Arg.Any<CancellationToken>());
        await _repository.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AStaleClaimDiscardsItsWork()
    {
        var target = PublishedTarget(chunkCount: 1);

        var outcome = await Embed(target.Job, claimedLease: Lease.AddMinutes(-5));

        outcome.Value.Should().Be(ProcessSourceVersionOutcome.Discarded);
        await _repository.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        target.Job.State.Should().Be(IngestionJobState.Processing);
    }

    [Fact]
    public async Task ARemovedSourceOrMissingJobDiscardsTheWork()
    {
        var target = PublishedTarget(chunkCount: 1);
        _repository.LockEmbeddingTargetAsync(CampaignId, target.Source.Id, target.Job.Id, Arg.Any<CancellationToken>())
            .Returns((EmbeddingTarget?)null);

        (await Embed(target.Job)).Value.Should().Be(ProcessSourceVersionOutcome.Discarded);
        await _repository.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    private async Task<Result<ProcessSourceVersionOutcome>> Embed(SourceIngestionJob job, DateTimeOffset? claimedLease = null) =>
        await new EmbedSourceVersionHandler(_repository, _embeddings, _events, _time).Handle(
            new EmbedSourceVersionCommand(new ClaimedIngestionJob(
                job.Id, job.CampaignId, Guid.NewGuid(), job.SourceVersionId, 1, claimedLease ?? Lease, IngestionJobKind.Embed)),
            CancellationToken.None);

    private PublishedVersion PublishedTarget(int chunkCount)
    {
        var source = Source.Create(CampaignId, SourceMetadata.Parse("Notas", null, null, null, null).Value, SourceOrigin.Paste, _time.GetUtcNow());
        var version = SourceVersion.Create(source, SourceText.Create("Texto").Value, null, _time.GetUtcNow());
        source.Publish(version, _time.GetUtcNow());
        var job = SourceIngestionJob.CreateEmbedding(version, _time.GetUtcNow());
        typeof(SourceIngestionJob).GetProperty(nameof(SourceIngestionJob.State))!.SetValue(job, IngestionJobState.Processing);
        typeof(SourceIngestionJob).GetProperty(nameof(SourceIngestionJob.Attempts))!.SetValue(job, 1);
        typeof(SourceIngestionJob).GetProperty(nameof(SourceIngestionJob.LeaseExpiresAt))!.SetValue(job, Lease);
        var chunks = Enumerable.Range(0, chunkCount)
            .Select(ordinal => SourceChunk.Create(version, new ChunkDraft(ordinal, [], ordinal + 1, ordinal + 1, $"Fragmento {ordinal}")))
            .ToList();

        _repository.GetEmbeddingWorkAsync(CampaignId, job.Id, Arg.Any<CancellationToken>()).Returns(new EmbeddingWork(source.Id, version.Id, chunks));
        _repository.LockEmbeddingTargetAsync(CampaignId, source.Id, job.Id, Arg.Any<CancellationToken>()).Returns(new EmbeddingTarget(source, job));
        return new PublishedVersion(source, version, job, chunks);
    }

    private sealed record PublishedVersion(Source Source, SourceVersion Version, SourceIngestionJob Job, IReadOnlyList<SourceChunk> Chunks);
}
