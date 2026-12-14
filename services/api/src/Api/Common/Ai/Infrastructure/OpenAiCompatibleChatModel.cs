using System.Runtime.CompilerServices;
using Api.SharedKernel;
using Microsoft.Extensions.AI;
using ChatCompletionOptions = OpenAI.Chat.ChatCompletionOptions;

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

    public async IAsyncEnumerable<ChatStreamUpdate> StreamAsync(
        ChatPrompt prompt, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        List<ChatMessage> messages = [new(ChatRole.System, prompt.Instructions), .. prompt.Turns.Select(ToMessage)];
        await using var updates = provider.GetStreamingResponseAsync(messages, Options(prompt), cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        string? model = null;
        ChatFinishReason? finishReason = null;
        long outputTokens = 0;
        var streamedText = false;
        Error? failure = null;
        while (true)
        {
            try
            {
                if (!await updates.MoveNextAsync())
                {
                    break;
                }
            }
            catch (Exception exception) when (ProviderFailures.Classify(exception, cancellationToken) is { } error)
            {
                failure = error;
                break;
            }

            var update = updates.Current;
            model ??= update.ModelId;
            finishReason = update.FinishReason ?? finishReason;
            outputTokens = update.Contents.OfType<UsageContent>()
                .Aggregate(outputTokens, (most, usage) => Math.Max(most, usage.Details.OutputTokenCount ?? 0));
            if (!string.IsNullOrEmpty(update.Text))
            {
                // Whitespace alone is no answer, as in CompleteAsync.
                streamedText |= !string.IsNullOrWhiteSpace(update.Text);
                yield return new ChatTextDelta(update.Text);
            }
        }

        if (failure is not null)
        {
            yield return new ChatStreamFailed(failure);
        }
        else if (finishReason == ChatFinishReason.Length || UsedTheWholeLimit(prompt, outputTokens))
        {
            yield return new ChatStreamFailed(AiErrors.Truncated);
        }
        else if (!streamedText)
        {
            yield return new ChatStreamFailed(AiErrors.InvalidResponse);
        }
        else
        {
            yield return new ChatStreamCompleted(model ?? options.ChatModel);
        }
    }

    /// <summary>
    /// Workers AI ends a stream cut at <c>max_tokens</c> with <c>finish_reason</c> <c>stop</c>, not <c>length</c>
    /// (measured 2026-12-14; its non-streamed replies say <c>length</c>), but its usage reports every token of the limit
    /// spent. A streamed reply that used the whole limit is therefore cut, so it is never shown as complete (`05`).
    /// </summary>
    private static bool UsedTheWholeLimit(ChatPrompt prompt, long outputTokens) =>
        prompt.MaxOutputTokens is { } limit && outputTokens >= limit;

    /// <summary>
    /// Reasoning is turned off: in the block 06 spike it tripled latency, shared and exhausted the output limit and
    /// leaked unplayed preparation (`05`). Reasoning text is never part of <see cref="ChatResponse.Text"/>.
    /// The output limit goes as <c>max_tokens</c>: the SDK's <c>max_completion_tokens</c> is ignored by Ollama 0.40,
    /// and the context budget relies on the limit being honoured (`05`).
    /// </summary>
    private static ChatOptions Options(ChatPrompt prompt) => new()
    {
        Reasoning = new ReasoningOptions { Effort = ReasoningEffort.None, Output = ReasoningOutput.None },
        RawRepresentationFactory = _ => CompletionOptions(prompt.MaxOutputTokens)
    };

#pragma warning disable SCME0001 // JsonPatch is the SDK's supported way to send a field it does not model.
    private static ChatCompletionOptions CompletionOptions(int? maxOutputTokens)
    {
        var completionOptions = new ChatCompletionOptions();
        if (maxOutputTokens is { } limit)
        {
            completionOptions.Patch.Set("$.max_tokens"u8, limit);
        }

        return completionOptions;
    }
#pragma warning restore SCME0001

    private static ChatMessage ToMessage(ChatTurn turn) => turn.Speaker switch
    {
        ChatSpeaker.User => new ChatMessage(ChatRole.User, turn.Text),
        ChatSpeaker.Assistant => new ChatMessage(ChatRole.Assistant, turn.Text),
        _ => throw new ArgumentOutOfRangeException(nameof(turn), turn.Speaker, "Unknown chat speaker.")
    };
}
