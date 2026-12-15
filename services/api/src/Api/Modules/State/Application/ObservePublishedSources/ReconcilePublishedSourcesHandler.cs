using Api.Modules.Sources.Application.PublishedSources;
using Api.Modules.State.Application.StateEvents;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.State.Application.ObservePublishedSources;

/// <summary>Considers every version published since State was enabled that it has not seen, so a lost signal is caught up (`03`).</summary>
public sealed class ReconcilePublishedSourcesHandler(
    ISender sender, IStateProposalRepository proposals, IStateQueries state, IStateEvents events, TimeProvider timeProvider)
    : IRequestHandler<ReconcilePublishedSourcesCommand, Result<int>>
{
    public async Task<Result<int>> Handle(ReconcilePublishedSourcesCommand command, CancellationToken cancellationToken)
    {
        var published = await sender.Send(new ListPublishedSourcesQuery(await state.GetEnabledAtAsync(cancellationToken)), cancellationToken);
        if (!published.IsSuccess)
        {
            return published.Error!;
        }

        var seen = await proposals.GetSeenVersionsAsync(cancellationToken);
        var recorded = 0;
        foreach (var source in published.Value.Where(source => !seen.Contains(source.VersionId)))
        {
            var propose = ProposableSource.ProposesAutomatically(source);
            if (!await proposals.SeeAsync(source, propose, timeProvider.GetUtcNow(), cancellationToken))
            {
                continue;
            }

            recorded++;
            if (propose)
            {
                events.Changed(source.CampaignId, source.SourceId);
            }
        }

        return recorded;
    }
}

/// <summary>Answers how many versions were seen for the first time.</summary>
public sealed record ReconcilePublishedSourcesCommand : IRequest<Result<int>>;
