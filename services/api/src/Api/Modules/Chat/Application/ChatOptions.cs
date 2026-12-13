namespace Api.Modules.Chat.Application;

public sealed class ChatOptions
{
    public const string SectionName = "Chat";

    /// <summary>
    /// The longest a turn may take, retrieval and generation together; past it the turn fails as
    /// <c>ai_provider_unavailable</c>. Each provider attempt still has its own timeout (`05`).
    /// </summary>
    public TimeSpan TurnTimeout { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>How often a turn's event stream sends a <c>: ping</c> comment (`06`).</summary>
    public TimeSpan PingInterval { get; set; } = TimeSpan.FromSeconds(15);
}
