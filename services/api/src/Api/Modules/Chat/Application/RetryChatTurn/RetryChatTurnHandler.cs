using System.Threading.Channels;
using Api.Modules.Chat.Domain;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.Chat.Application.RetryChatTurn;

public sealed record RetryChatTurnCommand(string CampaignId, string ThreadId, string TurnId)
    : IRequest<Result<ChannelReader<ChatTurnMessage>>>;

/// <summary>
/// Streams the thread's last turn again after it failed: same question and ordinal, with its answer, citations and
/// state replaced (`03`). It answers as asking does (`06`).
/// </summary>
public sealed class RetryChatTurnHandler(ChatLookup lookup, IChatRepository chats, IChatTurnRunner runner, TimeProvider timeProvider)
    : IRequestHandler<RetryChatTurnCommand, Result<ChannelReader<ChatTurnMessage>>>
{
    public async Task<Result<ChannelReader<ChatTurnMessage>>> Handle(RetryChatTurnCommand command, CancellationToken cancellationToken)
    {
        var key = await lookup.FindThreadKeyAsync(command.CampaignId, command.ThreadId, cancellationToken);
        if (!key.IsSuccess)
        {
            return key.Error!;
        }

        var turnId = ChatTurnErrors.ParseId(command.TurnId);
        if (!turnId.IsSuccess)
        {
            return turnId.Error!;
        }

        var thread = await chats.LockThreadAsync(key.Value.CampaignId, key.Value.ThreadId, cancellationToken);
        if (thread is null)
        {
            return ChatThreadIdParser.NotFound;
        }

        var turn = await chats.FindTurnAsync(thread.CampaignId, turnId.Value, cancellationToken);
        if (turn is null || turn.ThreadId != thread.Id)
        {
            await chats.ReleaseAsync(cancellationToken);
            return ChatTurnErrors.NotFound;
        }

        var last = await chats.FindLastTurnAsync(thread.CampaignId, thread.Id, cancellationToken);
        if (last?.State == ChatTurnState.Streaming)
        {
            await chats.ReleaseAsync(cancellationToken);
            return ChatTurnErrors.InProgress;
        }

        if (last?.Id != turn.Id || !turn.CanRetry)
        {
            await chats.ReleaseAsync(cancellationToken);
            return ChatTurnErrors.RetryUnavailable;
        }

        turn.Retry();
        await chats.DeleteCitationsAsync(thread.CampaignId, turn.Id, cancellationToken);
        thread.Retried(timeProvider.GetUtcNow());

        return await chats.SaveChangesAsync(CancellationToken.None) switch
        {
            ChatSaveOutcome.Saved => runner.Start(new ChatTurnWork(thread.CampaignId, thread.Id, turn.Id, ChatTurnMapping.ToDto(turn, []))),
            ChatSaveOutcome.TurnInProgress => ChatTurnErrors.InProgress,
            _ => ChatThreadIdParser.NotFound
        };
    }
}
