using Api.Modules.Sources.Domain;
using Api.Modules.State.Application.StateEvents;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.State.Application.RequestProposalRun;

/// <summary>The GM's action to propose changes from a source's published version (US-08, `03` On-demand runs).</summary>
public sealed class RequestProposalRunHandler(
    StateLookup lookup, StateSources sources, IStateProposalRepository proposals, IStateEvents events, TimeProvider timeProvider)
    : IRequestHandler<RequestProposalRunCommand, Result<StateSourceDto>>
{
    public const string NotProposableCode = "state_source_not_proposable";
    public const string TooLargeCode = "state_source_too_large";
    public const string InProgressCode = "state_run_in_progress";

    public async Task<Result<StateSourceDto>> Handle(RequestProposalRunCommand command, CancellationToken cancellationToken)
    {
        var campaignId = await lookup.FindCampaignAsync(command.CampaignId, cancellationToken);
        if (!campaignId.IsSuccess)
        {
            return campaignId.Error!;
        }

        var sourceId = SourceIdParser.Parse(command.SourceId);
        if (!sourceId.IsSuccess)
        {
            return sourceId.Error!;
        }

        var found = await FindAsync(campaignId.Value, sourceId.Value, cancellationToken);
        if (!found.IsSuccess)
        {
            return found.Error!;
        }

        if (found.Value.Dto.Proposable == StateProposableDto.TooLarge)
        {
            return Error.Conflict(TooLargeCode, "The source is too large to propose state changes; split it into smaller ones.");
        }

        if (found.Value is not { Dto.Proposable: StateProposableDto.Yes, Published: { } published })
        {
            return Error.Conflict(NotProposableCode, "Only a published occurred or canon source with a session number proposes state changes.");
        }

        if (!await proposals.RequestRunAsync(published, timeProvider.GetUtcNow(), cancellationToken))
        {
            return Error.Conflict(InProgressCode, "The source is already being read for state changes.");
        }

        events.Changed(campaignId.Value, sourceId.Value);
        var queued = await FindAsync(campaignId.Value, sourceId.Value, cancellationToken);
        return queued.IsSuccess ? queued.Value.Dto : queued.Error!;
    }

    private async Task<Result<StateSource>> FindAsync(Guid campaignId, Guid sourceId, CancellationToken cancellationToken)
    {
        var list = await sources.ListAsync(campaignId, cancellationToken);
        if (!list.IsSuccess)
        {
            return list.Error!;
        }

        var id = CanonicalUuid.Format(sourceId);
        return list.Value.FirstOrDefault(source => source.Dto.SourceId == id) is { } source ? source : SourceIdParser.NotFound;
    }
}

public sealed record RequestProposalRunCommand(string CampaignId, string SourceId) : IRequest<Result<StateSourceDto>>;
