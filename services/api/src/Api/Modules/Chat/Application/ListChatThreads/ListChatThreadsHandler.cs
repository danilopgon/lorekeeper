using Api.Modules.Campaigns.Application;
using Api.Modules.Campaigns.Domain;
using Api.Modules.Chat.Domain;
using Api.SharedKernel;
using MediatR;

using Api.Modules.Chat.Application;

namespace Api.Modules.Chat.Application.ListChatThreads;

public sealed record ListChatThreadsQuery(string CampaignId) : IRequest<Result<ChatThreadListDto>>;

public sealed class ListChatThreadsHandler(ChatLookup lookup, IChatQueries chats)
    : IRequestHandler<ListChatThreadsQuery, Result<ChatThreadListDto>>
{
    public async Task<Result<ChatThreadListDto>> Handle(ListChatThreadsQuery query, CancellationToken cancellationToken)
    {
        var campaignId = await lookup.FindCampaignAsync(query.CampaignId, cancellationToken);
        if (!campaignId.IsSuccess)
        {
            return campaignId.Error!;
        }

        return new ChatThreadListDto(await chats.ListThreadsAsync(campaignId.Value, cancellationToken));
    }
}
