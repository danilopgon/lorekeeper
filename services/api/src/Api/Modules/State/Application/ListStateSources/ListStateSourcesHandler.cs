using Api.SharedKernel;
using MediatR;

namespace Api.Modules.State.Application.ListStateSources;

public sealed class ListStateSourcesHandler(StateLookup lookup, StateSources sources) : IRequestHandler<ListStateSourcesQuery, Result<StateSourceListDto>>
{
    public async Task<Result<StateSourceListDto>> Handle(ListStateSourcesQuery query, CancellationToken cancellationToken)
    {
        var campaignId = await lookup.FindCampaignAsync(query.CampaignId, cancellationToken);
        if (!campaignId.IsSuccess)
        {
            return campaignId.Error!;
        }

        var list = await sources.ListAsync(campaignId.Value, cancellationToken);
        return list.IsSuccess ? new StateSourceListDto([.. list.Value.Select(source => source.Dto)]) : list.Error!;
    }
}

public sealed record ListStateSourcesQuery(string CampaignId) : IRequest<Result<StateSourceListDto>>;
