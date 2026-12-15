using Api.Modules.State.Domain;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.State.Application.ReadState;

public sealed class ListStateEntitiesHandler(StateLookup lookup, StateView view) : IRequestHandler<ListStateEntitiesQuery, Result<StateEntityListDto>>
{
    public async Task<Result<StateEntityListDto>> Handle(ListStateEntitiesQuery query, CancellationToken cancellationToken)
    {
        var campaignId = await lookup.FindCampaignAsync(query.CampaignId, cancellationToken);
        return campaignId.IsSuccess
            ? new StateEntityListDto(await view.ListEntitiesAsync(campaignId.Value, cancellationToken))
            : campaignId.Error!;
    }
}

public sealed record ListStateEntitiesQuery(string CampaignId) : IRequest<Result<StateEntityListDto>>;

public sealed class GetStateEntityHandler(StateLookup lookup, StateView view) : IRequestHandler<GetStateEntityQuery, Result<StateEntityDto>>
{
    public async Task<Result<StateEntityDto>> Handle(GetStateEntityQuery query, CancellationToken cancellationToken)
    {
        var key = await lookup.FindKeyAsync(query.CampaignId, StateId.Entity, query.EntityId, cancellationToken);
        return key.IsSuccess ? await view.FindEntityAsync(key.Value.CampaignId, key.Value.Id, cancellationToken) : key.Error!;
    }
}

public sealed record GetStateEntityQuery(string CampaignId, string EntityId) : IRequest<Result<StateEntityDto>>;

public sealed class ListStateProposalsHandler(StateLookup lookup, StateView view) : IRequestHandler<ListStateProposalsQuery, Result<StateProposalListDto>>
{
    public async Task<Result<StateProposalListDto>> Handle(ListStateProposalsQuery query, CancellationToken cancellationToken)
    {
        var campaignId = await lookup.FindCampaignAsync(query.CampaignId, cancellationToken);
        return campaignId.IsSuccess
            ? new StateProposalListDto(await view.ListProposalsAsync(campaignId.Value, cancellationToken))
            : campaignId.Error!;
    }
}

public sealed record ListStateProposalsQuery(string CampaignId) : IRequest<Result<StateProposalListDto>>;
