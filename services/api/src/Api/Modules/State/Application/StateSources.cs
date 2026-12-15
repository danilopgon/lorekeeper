using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.ListSources;
using Api.Modules.Sources.Application.PublishedSources;
using Api.Modules.State.Domain;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.State.Application;

/// <summary>Joins a campaign's sources, which Sources owns, with their proposal runs and pending proposals (`06`).</summary>
public sealed class StateSources(ISender sender, IStateQueries state)
{
    /// <summary>One per non-removed source, in the order Sources lists them.</summary>
    public async Task<Result<IReadOnlyList<StateSource>>> ListAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        var sources = await sender.Send(new ListSourcesQuery(CanonicalUuid.Format(campaignId)), cancellationToken);
        if (!sources.IsSuccess)
        {
            return sources.Error!;
        }

        var published = await sender.Send(new ListCampaignPublishedSourcesQuery(campaignId), cancellationToken);
        var versions = published.Value.ToDictionary(version => CanonicalUuid.Format(version.SourceId));
        var enabledAt = await state.GetEnabledAtAsync(cancellationToken);
        var runs = await state.GetRunsAsync(campaignId, cancellationToken);
        var pending = await state.CountPendingAsync(campaignId, cancellationToken);
        return sources.Value
            .Select(source => Describe(source, versions.GetValueOrDefault(source.Id), enabledAt, runs, pending))
            .ToList();
    }

    private static StateSource Describe(
        SourceDto source,
        PublishedSource? published,
        DateTimeOffset enabledAt,
        IReadOnlyDictionary<Guid, StateRun> runs,
        IReadOnlyDictionary<ProposalSource, int> pending)
    {
        if (published is null)
        {
            var proposable = ProposableSource.HasProposableStatus(source.KnowledgeStatus) ? StateProposableDto.NotPublished : StateProposableDto.No;
            return new StateSource(null, new StateSourceDto(source.Id, proposable, false, null, null, null, 0));
        }

        var run = runs.GetValueOrDefault(published.VersionId);
        return new StateSource(published, new StateSourceDto(
            source.Id,
            ProposableSource.Evaluate(published),
            published.PublishedAt > enabledAt && published.Bytes <= ProposableSource.MaxAutomaticBytes,
            published.Bytes,
            ProposableSource.EstimateNeurons(published.Bytes),
            run is null ? null : new StateRunDto(ToDto(run.State), run.ErrorCode, run.Attempts),
            ProposableSource.From(published) is { } current ? pending.GetValueOrDefault(current) : 0));
    }

    private static StateRunStateDto ToDto(StateProposalRunState state) => state switch
    {
        StateProposalRunState.Queued => StateRunStateDto.Queued,
        StateProposalRunState.Processing => StateRunStateDto.Processing,
        StateProposalRunState.Succeeded => StateRunStateDto.Succeeded,
        _ => StateRunStateDto.Failed
    };
}

/// <param name="Published">The version a run would read, or null when the source has none.</param>
public sealed record StateSource(PublishedSource? Published, StateSourceDto Dto);
