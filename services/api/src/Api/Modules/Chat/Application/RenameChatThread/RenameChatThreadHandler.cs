using Api.Modules.Campaigns.Application;
using Api.Modules.Campaigns.Domain;
using Api.Modules.Chat.Domain;
using Api.SharedKernel;
using MediatR;

using Api.Modules.Chat.Application;

namespace Api.Modules.Chat.Application.RenameChatThread;

public sealed record RenameChatThreadCommand(string CampaignId, string ThreadId, string? Title) : IRequest<Result<ChatThreadSummaryDto>>;

public sealed class RenameChatThreadHandler(ChatLookup lookup, IChatRepository chats)
    : IRequestHandler<RenameChatThreadCommand, Result<ChatThreadSummaryDto>>
{
    public async Task<Result<ChatThreadSummaryDto>> Handle(RenameChatThreadCommand command, CancellationToken cancellationToken)
    {
        var key = await lookup.FindThreadKeyAsync(command.CampaignId, command.ThreadId, cancellationToken);
        if (!key.IsSuccess)
        {
            return key.Error!;
        }

        var thread = await chats.FindThreadAsync(key.Value.CampaignId, key.Value.ThreadId, cancellationToken);
        if (thread is null)
        {
            return ChatThreadIdParser.NotFound;
        }

        var title = ChatThreadTitle.Create(command.Title);
        if (!title.IsSuccess)
        {
            return title.Error!;
        }

        thread.Rename(title.Value);
        await chats.SaveChangesAsync(cancellationToken);
        return ChatThreadMapping.ToSummary(thread);
    }
}
