using Api.SharedKernel;

namespace Api.Common.Ai;

/// <summary>Answers a conversation with the configured chat model (`05`).</summary>
public interface IChatModel
{
    /// <summary>The model's reply to <paramref name="prompt"/>; a provider failure is an <see cref="AiErrors"/> error.</summary>
    Task<Result<ChatReply>> CompleteAsync(ChatPrompt prompt, CancellationToken cancellationToken);
}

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
