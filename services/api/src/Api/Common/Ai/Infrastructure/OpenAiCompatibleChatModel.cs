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
            response = await provider.GetResponseAsync(messages, Options(prompt), cancellationToken);
        }
        catch (Exception exception) when (ProviderFailures.Classify(exception, cancellationToken) is { } error)
        {
            return error;
        }

        if (response.FinishReason == ChatFinishReason.Length)
        {
            return AiErrors.Truncated;
        }

        if (string.IsNullOrWhiteSpace(response.Text))
        {
            return AiErrors.InvalidResponse;
        }

        return new ChatReply(response.ModelId ?? options.ChatModel, response.Text);
    }

    /// <summary>
    /// Reasoning is turned off: in the block 06 spike it tripled latency, shared and exhausted the output limit and
    /// leaked unplayed preparation (`05`). Reasoning text is never part of <see cref="ChatResponse.Text"/>.
    /// </summary>
    private static ChatOptions Options(ChatPrompt prompt) => new()
    {
        MaxOutputTokens = prompt.MaxOutputTokens,
        Reasoning = new ReasoningOptions { Effort = ReasoningEffort.None, Output = ReasoningOutput.None }
    };

    private static ChatMessage ToMessage(ChatTurn turn) => turn.Speaker switch
    {
        ChatSpeaker.User => new ChatMessage(ChatRole.User, turn.Text),
        ChatSpeaker.Assistant => new ChatMessage(ChatRole.Assistant, turn.Text),
        _ => throw new ArgumentOutOfRangeException(nameof(turn), turn.Speaker, "Unknown chat speaker.")
    };
}
