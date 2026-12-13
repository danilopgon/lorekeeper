using Api.Modules.Chat.Domain;
using FluentAssertions;

namespace Unit.Modules.Chat.Domain;

public sealed class ChatQuestionTests
{
    [Fact]
    public void A_question_is_trimmed() =>
        ChatQuestion.Create("  ¿Quién es Mirela?  ").Value!.Value.Should().Be("¿Quién es Mirela?");

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("¿Quién\0 es?")]
    public void A_blank_question_or_one_with_U0000_is_rejected(string? value)
    {
        var question = ChatQuestion.Create(value);

        question.Error!.Code.Should().Be(ChatQuestion.InvalidCode);
        question.Error.Fields.Should().ContainSingle().Which.Field.Should().Be("question");
    }

    [Fact]
    public void Its_length_counts_characters_not_utf16_units()
    {
        var emoji = string.Concat(Enumerable.Repeat("🐉", ChatQuestion.MaxLength));

        ChatQuestion.Create(emoji).IsSuccess.Should().BeTrue();
        ChatQuestion.Create(emoji + "🐉").IsSuccess.Should().BeFalse();
    }

    [Fact]
    public void A_short_question_is_its_own_thread_title() =>
        ChatQuestion.Create("¿Quién es Mirela?").Value!.ThreadTitle.Should().Be("¿Quién es Mirela?");

    [Fact]
    public void A_long_question_is_cut_at_60_characters_with_an_ellipsis_without_splitting_a_character()
    {
        var question = ChatQuestion.Create(string.Concat(Enumerable.Repeat("🐉", 59)) + "ab").Value!;

        question.ThreadTitle.Should().Be(string.Concat(Enumerable.Repeat("🐉", 59)) + "a…");
    }
}
