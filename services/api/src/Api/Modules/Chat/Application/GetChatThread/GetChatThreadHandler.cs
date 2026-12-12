using Api.Modules.Campaigns.Application;
using Api.Modules.Campaigns.Domain;
using Api.Modules.Chat.Domain;
using Api.SharedKernel;
using MediatR;

using Api.Modules.Chat.Application;

namespace Api.Modules.Chat.Application.GetChatThread;

public sealed record GetChatThreadQuery(string CampaignId, string ThreadId) : IRequest<Result<ChatThreadDto>>;

public sealed class GetChatThreadHandler(ChatLookup lookup, IChatQueries chats)
    : IRequestHandler<GetChatThreadQuery, Result<ChatThreadDto>>
{
    public async Task<Result<ChatThreadDto>> Handle(GetChatThreadQuery query, CancellationToken cancellationToken)
    {
        var key = await lookup.FindThreadKeyAsync(query.CampaignId, query.ThreadId, cancellationToken);
        if (!key.IsSuccess)
        {
            return key.Error!;
        }

        var thread = await chats.GetThreadAsync(key.Value.CampaignId, key.Value.ThreadId, cancellationToken);
        return thread is null ? ChatThreadIdParser.NotFound : thread;
    }
}
