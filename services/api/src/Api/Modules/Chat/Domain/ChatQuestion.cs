using System.Text;
using Api.SharedKernel;

namespace Api.Modules.Chat.Domain;

/// <summary>A question asked in a thread: 1–1,000 characters once trimmed, never U+0000 (`03`, ChatTurn).</summary>
public sealed record ChatQuestion
{
    public const int MaxLength = 1000;
    public const int TitleLength = 60;
    public const string InvalidCode = "chat_question_invalid";
    private const char NullCharacter = (char)0;

    private ChatQuestion(string value) => Value = value;

    public string Value { get; }

    /// <summary>The title a thread takes from its first question: the question, cut at 60 characters with "…" (`03`).</summary>
    public string ThreadTitle
    {
        get
        {
            if (UnicodeScalars.Count(Value) <= TitleLength)
            {
                return Value;
            }

            var title = new StringBuilder();
            foreach (var rune in Value.EnumerateRunes().Take(TitleLength))
            {
                title.Append(rune.ToString());
            }

            return title.ToString().TrimEnd() + "…";
        }
    }

    public static Result<ChatQuestion> Create(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed) || UnicodeScalars.Count(trimmed) > MaxLength || trimmed.Contains(NullCharacter))
        {
            return Error.Validation(InvalidCode, $"Send a question of 1 to {MaxLength} characters.").ForField("question");
        }

        return new ChatQuestion(trimmed);
    }
}
