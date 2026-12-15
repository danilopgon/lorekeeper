using Api.Modules.Sources.Application.PublishedSources;
using Api.Modules.State.Application.StateEvents;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.State.Application.ObservePublishedSources;

/// <summary>
/// Considers a source's published version once (`03`, StateProposalRun): the first time State sees it, it queues a run if
/// the source qualifies then. Metadata edits also signal a source, but its version was already seen, so they queue nothing.
/// </summary>
public sealed class ObservePublishedSourceHandler(
    ISender sender, IStateProposalRepository proposals, IStateQueries state, IStateEvents events, TimeProvider timeProvider)
    : IRequestHandler<ObservePublishedSourceCommand, Result<bool>>
{
    public async Task<Result<bool>> Handle(ObservePublishedSourceCommand command, CancellationToken cancellationToken)
    {
        var published = await sender.Send(new GetPublishedSourceQuery(command.CampaignId, command.SourceId), cancellationToken);
        if (!published.IsSuccess)
        {
            return published.Error!;
        }

        if (published.Value is not { } source || source.PublishedAt <= await state.GetEnabledAtAsync(cancellationToken))
        {
            return false;
        }

        var propose = ProposableSource.ProposesAutomatically(source);
        var seen = await proposals.SeeAsync(source, propose, timeProvider.GetUtcNow(), cancellationToken);
        if (seen && propose)
        {
            events.Changed(source.CampaignId, source.SourceId);
        }

        return seen;
    }
}

/// <summary>Answers whether a version was seen for the first time.</summary>
public sealed record ObservePublishedSourceCommand(Guid CampaignId, Guid SourceId) : IRequest<Result<bool>>;
