using Api.Modules.Campaigns.Application;
using Api.Modules.Campaigns.Domain;
using Api.Modules.Chat.Domain;
using Api.SharedKernel;
using MediatR;

using Api.Modules.Chat.Application;

namespace Api.Modules.Chat.Application.DeleteChatThread;

public sealed record DeleteChatThreadCommand(string CampaignId, string ThreadId) : IRequest<Result<Unit>>;

/// <summary>Deletes the thread; its turns and citations go with it (`03`).</summary>
public sealed class DeleteChatThreadHandler(ChatLookup lookup, IChatRepository chats)
    : IRequestHandler<DeleteChatThreadCommand, Result<Unit>>
{
    public async Task<Result<Unit>> Handle(DeleteChatThreadCommand command, CancellationToken cancellationToken)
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

        chats.Delete(thread);
        await chats.SaveChangesAsync(cancellationToken);
        return Unit.Value;
    }
}
