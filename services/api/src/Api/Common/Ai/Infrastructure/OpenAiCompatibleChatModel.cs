using Api.SharedKernel;
using Microsoft.Extensions.AI;

namespace Api.Common.Ai.Infrastructure;

/// <summary>Chat through an OpenAI-compatible <c>/v1/chat/completions</c> endpoint.</summary>
internal sealed class OpenAiCompatibleChatModel(IChatClient provider, AiOptions options) : IChatModel
{
    public async Task<Result<ChatReply>> CompleteAsync(ChatPrompt prompt, CancellationToken cancellationToken)
    {
        List<ChatMessage> messages = [new(ChatRole.System, prompt.Instructions), .. prompt.Turns.Select(ToMessage)];

        ChatResponse response;
        try
        {
            response = await provider.GetResponseAsync(messages, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (ProviderFailures.Classify(exception, cancellationToken) is { } error)
        {
            return error;
        }

        if (string.IsNullOrWhiteSpace(response.Text))
        {
            return AiErrors.InvalidResponse;
        }

        return new ChatReply(response.ModelId ?? options.ChatModel, response.Text);
    }

    private static ChatMessage ToMessage(ChatTurn turn) => turn.Speaker switch
    {
        ChatSpeaker.User => new ChatMessage(ChatRole.User, turn.Text),
        ChatSpeaker.Assistant => new ChatMessage(ChatRole.Assistant, turn.Text),
        _ => throw new ArgumentOutOfRangeException(nameof(turn), turn.Speaker, "Unknown chat speaker.")
    };
}
