using Api.Modules.Chat.Application;
using Api.SharedKernel;
using MediatR;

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
