using Api.Modules.Campaigns.Application;
using Api.Modules.Campaigns.Domain;
using Api.Modules.Chat.Domain;
using Api.SharedKernel;
using MediatR;

using Api.Modules.Chat.Application;

namespace Api.Modules.Chat.Application.CreateChatThread;

public sealed record CreateChatThreadCommand(string CampaignId) : IRequest<Result<ChatThreadDto>>;

public sealed class CreateChatThreadHandler(ChatLookup lookup, IChatRepository chats, TimeProvider timeProvider)
    : IRequestHandler<CreateChatThreadCommand, Result<ChatThreadDto>>
{
    public async Task<Result<ChatThreadDto>> Handle(CreateChatThreadCommand command, CancellationToken cancellationToken)
    {
        var campaignId = await lookup.FindCampaignAsync(command.CampaignId, cancellationToken);
        if (!campaignId.IsSuccess)
        {
            return campaignId.Error!;
        }

        var thread = ChatThread.Create(campaignId.Value, timeProvider.GetUtcNow());
        chats.Add(thread);
        await chats.SaveChangesAsync(cancellationToken);

        var summary = ChatThreadMapping.ToSummary(thread);
        return new ChatThreadDto(summary.Id, summary.CampaignId, summary.Title, summary.CreatedAt, summary.LastActivityAt, []);
    }
}
