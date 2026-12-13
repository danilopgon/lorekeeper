using Api.SharedKernel;

namespace Api.Modules.Chat.Domain;

/// <summary>One Chat conversation inside a campaign (`03`, Chat).</summary>
public sealed class ChatThread
{
    private ChatThread()
    {
    }

    private ChatThread(Guid id, Guid campaignId, DateTimeOffset now)
    {
        Id = id;
        CampaignId = campaignId;
        CreatedAt = now;
        LastActivityAt = now;
    }

    public Guid Id { get; private set; }
    public Guid CampaignId { get; private set; }

    /// <summary>Null until the first question is accepted.</summary>
    public string? Title { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset LastActivityAt { get; private set; }

    /// <summary>Times keep PostgreSQL's microsecond precision, so the created thread reads back exactly as it was returned.</summary>
    public static ChatThread Create(Guid campaignId, DateTimeOffset now) => new(Guid.NewGuid(), campaignId, ChatTime.Stored(now));

    /// <summary>Renaming never changes <see cref="LastActivityAt"/>.</summary>
    public void Rename(ChatThreadTitle title) => Title = title.Value;

    /// <summary>An accepted question: the first one names the thread, and every one is its latest activity (`03`).</summary>
    public void Asked(ChatQuestion question, DateTimeOffset now)
    {
        Title ??= question.ThreadTitle;
        LastActivityAt = ChatTime.Stored(now);
    }

    /// <summary>A retried question is the thread's latest activity; the title stays.</summary>
    public void Retried(DateTimeOffset now) => LastActivityAt = ChatTime.Stored(now);
}

/// <summary>Server times as PostgreSQL stores them, to the microsecond, so what is returned reads back the same.</summary>
public static class ChatTime
{
    public static DateTimeOffset Stored(DateTimeOffset now)
    {
        var utc = now.ToUniversalTime();
        return utc.AddTicks(-(utc.Ticks % TimeSpan.TicksPerMicrosecond));
    }
}

/// <summary>A thread title set by renaming: 1–120 characters once trimmed, never U+0000 (`03`).</summary>
public sealed record ChatThreadTitle
{
    public const int MaxLength = 120;
    public const string InvalidCode = "chat_thread_title_invalid";
    private const char NullCharacter = (char)0;

    private ChatThreadTitle(string value) => Value = value;

    public string Value { get; }

    public static Result<ChatThreadTitle> Create(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed) || UnicodeScalars.Count(trimmed) > MaxLength || trimmed.Contains(NullCharacter))
        {
            return Error.Validation(InvalidCode, $"Send a title of 1 to {MaxLength} characters.").ForField("title");
        }

        return new ChatThreadTitle(trimmed);
    }
}

public static class ChatThreadIdParser
{
    public const string InvalidCode = "chat_thread_id_invalid";
    public const string NotFoundCode = "chat_thread_not_found";

    /// <summary>Also the answer for a thread of another campaign.</summary>
    public static Error NotFound { get; } = Error.NotFound(NotFoundCode, "Chat thread was not found.");

    public static Result<Guid> Parse(string? value) =>
        CanonicalUuid.TryParse(value, out var id)
            ? id
            : Error.Validation(InvalidCode, "Chat thread id is invalid.");
}
