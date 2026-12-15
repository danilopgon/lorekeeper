using Api.SharedKernel;

namespace Api.Modules.Chat.Domain;

public enum ChatTurnState
{
    Streaming,
    Completed,
    Failed
}

public enum ChatGrounding
{
    Cited,
    Limitation
}

public enum ChatCitationRole
{
    Cited,
    Closest
}

/// <summary>One question of a thread and its answer (`03`, Chat): streaming, then completed or failed.</summary>
public sealed class ChatTurn
{
    private ChatTurn()
    {
        Question = null!;
    }

    private ChatTurn(ChatThread thread, int ordinal, ChatQuestion question, DateTimeOffset now)
    {
        Id = Guid.NewGuid();
        ThreadId = thread.Id;
        CampaignId = thread.CampaignId;
        Ordinal = ordinal;
        Question = question.Value;
        State = ChatTurnState.Streaming;
        CreatedAt = ChatTime.Stored(now);
    }

    public Guid Id { get; private set; }
    public Guid ThreadId { get; private set; }
    public Guid CampaignId { get; private set; }
    public int Ordinal { get; private set; }
    public string Question { get; private set; }
    public ChatTurnState State { get; private set; }
    public string? Answer { get; private set; }
    public ChatGrounding? Grounding { get; private set; }

    /// <summary>The citation numbers of the sentences that mark a contradiction (`03`, `05`); empty unless completed with one.</summary>
    public int[] Contradiction { get; private set; } = [];
    public string? ErrorCode { get; private set; }
    public string? Model { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }

    public static ChatTurn Start(ChatThread thread, int ordinal, ChatQuestion question, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(ordinal, 1);
        return new(thread, ordinal, question, now);
    }

    /// <summary>Only a failed turn can be retried; it keeps its question and ordinal and streams again (`03`).</summary>
    public bool CanRetry => State == ChatTurnState.Failed;

    public void Retry()
    {
        if (!CanRetry)
        {
            throw new InvalidOperationException("Only a failed turn can be retried.");
        }

        State = ChatTurnState.Streaming;
        Answer = null;
        Grounding = null;
        Contradiction = [];
        ErrorCode = null;
        Model = null;
        CompletedAt = null;
    }

    /// <summary>The text sent so far, which a streaming turn stores as its answer (`05`, Streaming).</summary>
    public void Streamed(string answer)
    {
        EnsureStreaming();
        Answer = answer;
    }

    public void Complete(string answer, ChatGrounding grounding, IReadOnlyList<int> contradiction, string model, DateTimeOffset now)
    {
        EnsureStreaming();
        if (grounding == ChatGrounding.Limitation && contradiction.Count > 0)
        {
            throw new ArgumentException("A limitation never marks a contradiction.", nameof(contradiction));
        }

        Answer = answer;
        Grounding = grounding;
        Contradiction = [.. contradiction];
        Model = model;
        CompletedAt = ChatTime.Stored(now);
        State = ChatTurnState.Completed;
    }

    /// <summary>The partial answer stays for diagnosis; it is never returned (`06`).</summary>
    public void Fail(string errorCode, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        EnsureStreaming();
        ErrorCode = errorCode;
        CompletedAt = ChatTime.Stored(now);
        State = ChatTurnState.Failed;
    }

    private void EnsureStreaming()
    {
        if (State != ChatTurnState.Streaming)
        {
            throw new InvalidOperationException($"The turn is {State}, not streaming.");
        }
    }
}

/// <summary>A snapshot of one evidence fragment as an answer used it (`03`, Chat): it stays readable after the source changes.</summary>
public sealed class ChatCitation
{
    private ChatCitation()
    {
        SourceTitle = null!;
        KnowledgeStatus = null!;
        HeadingPath = [];
        Text = null!;
    }

    private ChatCitation(ChatTurn turn, int position, int? number, ChatCitationRole role, ChatCitationSnapshot snapshot)
    {
        Id = Guid.NewGuid();
        TurnId = turn.Id;
        CampaignId = turn.CampaignId;
        Position = position;
        Number = number;
        Role = role;
        SourceId = snapshot.SourceId;
        SourceVersionId = snapshot.SourceVersionId;
        ChunkId = snapshot.ChunkId;
        SourceTitle = snapshot.SourceTitle;
        KnowledgeStatus = snapshot.KnowledgeStatus;
        SessionNumber = snapshot.SessionNumber;
        HeadingPath = [.. snapshot.HeadingPath];
        StartLine = snapshot.StartLine;
        EndLine = snapshot.EndLine;
        Text = snapshot.Text;
        Fact = snapshot.Fact;
    }

    /// <summary>A cited fragment has its number; a closest fragment has none (`03`, ChatCitation).</summary>
    public static ChatCitation Create(ChatTurn turn, int position, int? number, ChatCitationRole role, ChatCitationSnapshot snapshot)
    {
        if (role == ChatCitationRole.Closest && snapshot.Fact is not null)
        {
            throw new ArgumentException("A fact is never a closest fragment.", nameof(snapshot));
        }

        if ((role == ChatCitationRole.Cited) != number.HasValue)
        {
            throw new ArgumentException("Only a cited fragment has a number.", nameof(number));
        }

        return new(turn, position, number, role, snapshot);
    }

    public Guid Id { get; private set; }
    public Guid TurnId { get; private set; }
    public Guid CampaignId { get; private set; }

    /// <summary>Display order within the turn: cited fragments by number, then closest fragments by rank.</summary>
    public int Position { get; private set; }

    /// <summary>1, 2… in order of first appearance; null for a closest fragment.</summary>
    public int? Number { get; private set; }

    public ChatCitationRole Role { get; private set; }
    public Guid SourceId { get; private set; }
    public Guid SourceVersionId { get; private set; }
    public Guid ChunkId { get; private set; }
    public string SourceTitle { get; private set; }

    /// <summary>The source's knowledge status when the answer was given, as its API name (`06`).</summary>
    public string KnowledgeStatus { get; private set; }

    public int? SessionNumber { get; private set; }
    public string[] HeadingPath { get; private set; }
    public int StartLine { get; private set; }
    public int EndLine { get; private set; }
    public string Text { get; private set; }

    /// <summary>The accepted fact the answer used, accepted from this fragment; null when it used the fragment itself.</summary>
    public ChatCitedFact? Fact { get; private set; }
}

/// <summary>An accepted fact of the campaign's state as it was when an answer cited it (`03`); the GM may have changed or deleted it since.</summary>
public sealed record ChatCitedFact(Guid FactId, string Entity, string Key, string Value, bool Edited);

/// <summary>What a citation keeps of the fragment and its source as the answer used them.</summary>
public sealed record ChatCitationSnapshot(
    Guid SourceId,
    Guid SourceVersionId,
    Guid ChunkId,
    string SourceTitle,
    string KnowledgeStatus,
    int? SessionNumber,
    IReadOnlyList<string> HeadingPath,
    int StartLine,
    int EndLine,
    string Text,
    ChatCitedFact? Fact = null);

public static class ChatTurnErrors
{
    public const string InProgressCode = "chat_turn_in_progress";
    public const string InterruptedCode = "chat_turn_interrupted";

    public static Error InProgress { get; } = Error.Conflict(InProgressCode, "The thread is already answering a question.");

    public static Error RetryUnavailable { get; } =
        Error.Conflict("chat_retry_unavailable", "Only the last turn of a thread can be retried, and only when it failed.");

    public static Error NotFound { get; } = Error.NotFound("chat_turn_not_found", "Chat turn was not found.");

    public static Result<Guid> ParseId(string? value) =>
        CanonicalUuid.TryParse(value, out var id)
            ? id
            : Error.Validation("chat_turn_id_invalid", "Chat turn id is invalid.");
}

public static class ChatCitationErrors
{
    /// <summary>Also the answer for a citation of another campaign, or of a failed turn, which shows none (`06`).</summary>
    public static Error NotFound { get; } = Error.NotFound("chat_citation_not_found", "Chat citation was not found.");

    public static Result<Guid> ParseId(string? value) =>
        CanonicalUuid.TryParse(value, out var id)
            ? id
            : Error.Validation("chat_citation_id_invalid", "Chat citation id is invalid.");
}
