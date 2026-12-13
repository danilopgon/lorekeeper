using Api.Modules.Chat.Domain;

namespace Api.Modules.Chat.Application;

/// <summary>
/// Writes of the Chat module. <see cref="LockThreadAsync"/> holds the thread row until <see cref="SaveChangesAsync"/>
/// commits or <see cref="ReleaseAsync"/> rolls back, so two questions to one thread are decided one after the other.
/// </summary>
public interface IChatRepository
{
    void Add(ChatThread thread);

    void Add(ChatTurn turn);

    void Add(ChatCitation citation);

    Task<ChatThread?> FindThreadAsync(Guid campaignId, Guid threadId, CancellationToken cancellationToken);

    /// <summary>Opens a transaction and locks the thread; null (and released) when the campaign has no such thread.</summary>
    Task<ChatThread?> LockThreadAsync(Guid campaignId, Guid threadId, CancellationToken cancellationToken);

    /// <summary>The thread's turn with the highest ordinal, or null for a thread with no question yet.</summary>
    Task<ChatTurn?> FindLastTurnAsync(Guid campaignId, Guid threadId, CancellationToken cancellationToken);

    Task<ChatTurn?> FindTurnAsync(Guid campaignId, Guid turnId, CancellationToken cancellationToken);

    /// <summary>The thread's completed turns before <paramref name="ordinal"/>, oldest first, at most <paramref name="count"/>.</summary>
    Task<IReadOnlyList<ChatTurn>> CompletedTurnsBeforeAsync(
        Guid campaignId, Guid threadId, int ordinal, int count, CancellationToken cancellationToken);

    /// <summary>Deletes the turn's citations inside the open transaction, as a retry replaces them (`03`).</summary>
    Task DeleteCitationsAsync(Guid campaignId, Guid turnId, CancellationToken cancellationToken);

    void Delete(ChatThread thread);

    Task<ChatSaveOutcome> SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>Ends a unit of work that writes nothing: discards pending changes and frees the thread lock.</summary>
    Task ReleaseAsync(CancellationToken cancellationToken);

    /// <summary>Fails every turn still streaming with <paramref name="errorCode"/>; returns how many there were.</summary>
    Task<int> FailStreamingTurnsAsync(string errorCode, DateTimeOffset now, CancellationToken cancellationToken);
}

public enum ChatSaveOutcome
{
    Saved,

    /// <summary>The thread already has a streaming turn: the database's one-streaming-turn rule decided a race.</summary>
    TurnInProgress,

    /// <summary>The thread, or the turn, was deleted meanwhile; nothing was written.</summary>
    Gone
}
