using System.Threading.Channels;
using Api.Modules.Chat.Domain;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.Chat.Application.AskChatQuestion;

public sealed record AskChatQuestionCommand(string CampaignId, string ThreadId, string? Question)
    : IRequest<Result<ChannelReader<ChatTurnMessage>>>;

/// <summary>
/// Starts a turn and hands it to the runner (`06`, asking). The turn's ordinal, the thread's title and its last
/// activity are written in the transaction that inserts the turn, under the thread's lock.
/// </summary>
public sealed class AskChatQuestionHandler(ChatLookup lookup, IChatRepository chats, IChatTurnRunner runner, TimeProvider timeProvider)
    : IRequestHandler<AskChatQuestionCommand, Result<ChannelReader<ChatTurnMessage>>>
{
    public async Task<Result<ChannelReader<ChatTurnMessage>>> Handle(AskChatQuestionCommand command, CancellationToken cancellationToken)
    {
        var key = await lookup.FindThreadKeyAsync(command.CampaignId, command.ThreadId, cancellationToken);
        if (!key.IsSuccess)
        {
            return key.Error!;
        }

        var thread = await chats.LockThreadAsync(key.Value.CampaignId, key.Value.ThreadId, cancellationToken);
        if (thread is null)
        {
            return ChatThreadIdParser.NotFound;
        }

        var question = ChatQuestion.Create(command.Question);
        if (!question.IsSuccess)
        {
            await chats.ReleaseAsync(cancellationToken);
            return question.Error!;
        }

        var last = await chats.FindLastTurnAsync(thread.CampaignId, thread.Id, cancellationToken);
        if (last?.State == ChatTurnState.Streaming)
        {
            await chats.ReleaseAsync(cancellationToken);
            return ChatTurnErrors.InProgress;
        }

        var now = timeProvider.GetUtcNow();
        var turn = ChatTurn.Start(thread, (last?.Ordinal ?? 0) + 1, question.Value!, now);
        thread.Asked(question.Value!, now);
        chats.Add(turn);

        // Once the turn may be committed, the request's cancellation no longer applies: the runner must get it.
        return await chats.SaveChangesAsync(CancellationToken.None) switch
        {
            ChatSaveOutcome.Saved => runner.Start(new ChatTurnWork(thread.CampaignId, thread.Id, turn.Id, ChatTurnMapping.ToDto(turn, []))),
            ChatSaveOutcome.TurnInProgress => ChatTurnErrors.InProgress,
            _ => ChatThreadIdParser.NotFound
        };
    }
}
