using Api.Modules.Chat.Application;
using Api.Modules.Chat.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Api.Modules.Chat.Infrastructure.Persistence;

public sealed class ChatRepository(ChatDbContext dbContext) : IChatRepository, IAsyncDisposable
{
    /// <summary>Unique indexes whose violation means another turn of the thread started first.</summary>
    private static readonly HashSet<string> TurnRaceIndexes = ["ux_chat_turns_one_streaming_per_thread", "IX_chat_turns_thread_id_ordinal"];

    private IDbContextTransaction? _transaction;

    public void Add(ChatThread thread) => dbContext.Threads.Add(thread);

    public void Add(ChatTurn turn) => dbContext.Turns.Add(turn);

    public void Add(ChatCitation citation) => dbContext.Citations.Add(citation);

    public Task<ChatThread?> FindThreadAsync(Guid campaignId, Guid threadId, CancellationToken cancellationToken) =>
        dbContext.Threads.SingleOrDefaultAsync(thread => thread.Id == threadId && thread.CampaignId == campaignId, cancellationToken);

    /// <summary><c>FOR UPDATE</c> outside a transaction would release the lock at once, so it opens one.</summary>
    public async Task<ChatThread?> LockThreadAsync(Guid campaignId, Guid threadId, CancellationToken cancellationToken)
    {
        _transaction ??= await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var locked = (await dbContext.Threads
                .FromSql($"SELECT * FROM chat_threads WHERE id = {threadId} AND campaign_id = {campaignId} FOR UPDATE")
                .ToListAsync(cancellationToken))
            .SingleOrDefault();

        if (locked is null)
        {
            await ReleaseAsync(cancellationToken);
        }

        return locked;
    }

    public Task<ChatTurn?> FindLastTurnAsync(Guid campaignId, Guid threadId, CancellationToken cancellationToken) =>
        dbContext.Turns
            .Where(turn => turn.ThreadId == threadId && turn.CampaignId == campaignId)
            .OrderByDescending(turn => turn.Ordinal)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<ChatTurn?> FindTurnAsync(Guid campaignId, Guid turnId, CancellationToken cancellationToken) =>
        dbContext.Turns.SingleOrDefaultAsync(turn => turn.Id == turnId && turn.CampaignId == campaignId, cancellationToken);

    public async Task<IReadOnlyList<ChatTurn>> CompletedTurnsBeforeAsync(
        Guid campaignId, Guid threadId, int ordinal, int count, CancellationToken cancellationToken)
    {
        var newestFirst = await dbContext.Turns.AsNoTracking()
            .Where(turn => turn.ThreadId == threadId && turn.CampaignId == campaignId
                && turn.Ordinal < ordinal && turn.State == ChatTurnState.Completed)
            .OrderByDescending(turn => turn.Ordinal)
            .Take(count)
            .ToListAsync(cancellationToken);

        newestFirst.Reverse();
        return newestFirst;
    }

    public Task DeleteCitationsAsync(Guid campaignId, Guid turnId, CancellationToken cancellationToken) =>
        dbContext.Citations
            .Where(citation => citation.TurnId == turnId && citation.CampaignId == campaignId)
            .ExecuteDeleteAsync(cancellationToken);

    public void Delete(ChatThread thread) => dbContext.Threads.Remove(thread);

    public async Task<ChatSaveOutcome> SaveChangesAsync(CancellationToken cancellationToken)
    {
        ChatSaveOutcome outcome;
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            outcome = ChatSaveOutcome.Saved;
        }
        catch (DbUpdateConcurrencyException)
        {
            // An update that found no row: the thread was deleted and its turns went with it.
            outcome = ChatSaveOutcome.Gone;
        }
        catch (DbUpdateException exception) when (IsTurnRace(exception))
        {
            outcome = ChatSaveOutcome.TurnInProgress;
        }
        catch (DbUpdateException exception) when (IsDeletedMeanwhile(exception))
        {
            // A citation of a turn whose thread was deleted meanwhile.
            outcome = ChatSaveOutcome.Gone;
        }

        if (outcome == ChatSaveOutcome.Saved)
        {
            await EndTransactionAsync(commit: true, cancellationToken);
        }
        else
        {
            await ReleaseAsync(cancellationToken);
        }

        return outcome;
    }

    private static bool IsTurnRace(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: { } index }
        && TurnRaceIndexes.Contains(index);

    private static bool IsDeletedMeanwhile(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.ForeignKeyViolation,
            ConstraintName: "fk_chat_citations_turn" or "fk_chat_turns_thread"
        };

    public async Task ReleaseAsync(CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();
        await EndTransactionAsync(commit: false, cancellationToken);
    }

    public Task<int> FailStreamingTurnsAsync(string errorCode, DateTimeOffset now, CancellationToken cancellationToken) =>
        dbContext.Turns
            .Where(turn => turn.State == ChatTurnState.Streaming)
            .ExecuteUpdateAsync(
                turns => turns
                    .SetProperty(turn => turn.State, ChatTurnState.Failed)
                    .SetProperty(turn => turn.ErrorCode, errorCode)
                    .SetProperty(turn => turn.CompletedAt, ChatTime.Stored(now)),
                cancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (_transaction is not null)
        {
            await _transaction.DisposeAsync();
            _transaction = null;
        }
    }

    private async Task EndTransactionAsync(bool commit, CancellationToken cancellationToken)
    {
        if (_transaction is null)
        {
            return;
        }

        if (commit)
        {
            await _transaction.CommitAsync(cancellationToken);
        }
        else
        {
            await _transaction.RollbackAsync(cancellationToken);
        }

        await _transaction.DisposeAsync();
        _transaction = null;
    }
}
