using Api.Modules.Sources.Application.Notion;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.Sources.Application.GetNotion;

public sealed class GetNotionHandler(SourceLookup lookup, INotionQueries notion, INotionSettings settings)
    : IRequestHandler<GetNotionQuery, Result<NotionDto>>
{
    public async Task<Result<NotionDto>> Handle(GetNotionQuery query, CancellationToken cancellationToken)
    {
        var campaignId = await lookup.FindCampaignAsync(query.CampaignId, cancellationToken);
        if (!campaignId.IsSuccess)
        {
            return campaignId.Error!;
        }

        return NotionDto.From(settings.IsConfigured, await notion.GetAsync(campaignId.Value, cancellationToken));
    }
}

public sealed record GetNotionQuery(string CampaignId) : IRequest<Result<NotionDto>>;
