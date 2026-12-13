using Api.SharedKernel;

namespace Api.Common.Ai;

/// <summary>Answers a conversation with the configured chat model (`05`).</summary>
public interface IChatModel
{
    /// <summary>The model's reply to <paramref name="prompt"/>; a provider failure is an <see cref="AiErrors"/> error.</summary>
    Task<Result<ChatReply>> CompleteAsync(ChatPrompt prompt, CancellationToken cancellationToken);

    /// <summary>
    /// The reply as it is generated: text deltas, then exactly one <see cref="ChatStreamCompleted"/> or
    /// <see cref="ChatStreamFailed"/>. A provider failure, even after text has streamed, ends the stream as
    /// <see cref="ChatStreamFailed"/>; only the caller's cancellation throws.
    /// </summary>
    IAsyncEnumerable<ChatStreamUpdate> StreamAsync(ChatPrompt prompt, CancellationToken cancellationToken);
}

public abstract record ChatStreamUpdate;

public sealed record ChatTextDelta(string Text) : ChatStreamUpdate;

public sealed record ChatStreamCompleted(string Model) : ChatStreamUpdate;

/// <summary>An <see cref="AiErrors"/> error: a reply cut at its output limit is <see cref="AiErrors.Truncated"/>.</summary>
public sealed record ChatStreamFailed(Error Error) : ChatStreamUpdate;

public enum ChatSpeaker
{
    User,
    Assistant
}

public sealed record ChatTurn(ChatSpeaker Speaker, string Text);

/// <summary>System instructions kept apart from the turns, as `05` requires.</summary>
public sealed record ChatPrompt(string Instructions, IReadOnlyList<ChatTurn> Turns)
{
    /// <summary>A reply cut at this many tokens is <see cref="AiErrors.Truncated"/>, never a complete answer (`05`).</summary>
    public int? MaxOutputTokens { get; init; }
}

public sealed record ChatReply(string Model, string Text);
