using System.Threading.Channels;

namespace Api.Modules.Chat.Application;

/// <summary>
/// Answers a started turn in the background. The turn does not depend on its client: if the request goes away, the
/// answer still finishes and is stored (`03`, ChatTurn).
/// </summary>
public interface IChatTurnRunner
{
    /// <summary>
    /// Starts answering and returns the turn's events, beginning with <c>turn-started</c> and ending with exactly one
    /// <c>turn-completed</c> or <c>turn-failed</c>. The events are buffered, so the answer never waits for a reader.
    /// </summary>
    ChannelReader<ChatTurnMessage> Start(ChatTurnWork turn);
}

/// <param name="Started">The turn as it was stored when it started streaming.</param>
public sealed record ChatTurnWork(Guid CampaignId, Guid ThreadId, Guid TurnId, ChatTurnDto Started);

/// <summary>One server-sent event: its name and its data.</summary>
public sealed record ChatTurnMessage(string EventName, object Data);
