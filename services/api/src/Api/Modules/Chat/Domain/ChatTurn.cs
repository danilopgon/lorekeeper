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

/// <summary>One question of a thread and its answer (`03`, Chat). Block 06 slice 4c drives its lifecycle.</summary>
public sealed class ChatTurn
{
    private ChatTurn()
    {
        Question = null!;
    }

    public Guid Id { get; private set; }
    public Guid ThreadId { get; private set; }
    public Guid CampaignId { get; private set; }
    public int Ordinal { get; private set; }
    public string Question { get; private set; }
    public ChatTurnState State { get; private set; }
    public string? Answer { get; private set; }
    public ChatGrounding? Grounding { get; private set; }
    public string? ErrorCode { get; private set; }
    public string? Model { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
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
}
