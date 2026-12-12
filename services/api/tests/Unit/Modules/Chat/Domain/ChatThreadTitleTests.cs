using Api.Modules.Chat.Domain;
using FluentAssertions;

namespace Unit.Modules.Chat.Domain;

public sealed class ChatThreadTitleTests
{
    [Fact]
    public void A_title_is_trimmed() =>
        ChatThreadTitle.Create("  Mirela y el puerto  ").Value!.Value.Should().Be("Mirela y el puerto");

    [Fact]
    public void Its_length_counts_characters_not_utf16_units()
    {
        var emoji = string.Concat(Enumerable.Repeat("🐉", ChatThreadTitle.MaxLength));

        ChatThreadTitle.Create(emoji).IsSuccess.Should().BeTrue();
        ChatThreadTitle.Create(emoji + "🐉").IsSuccess.Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Mire\0la")]
    public void A_blank_title_or_one_with_U0000_is_rejected(string? value)
    {
        var title = ChatThreadTitle.Create(value);

        title.IsSuccess.Should().BeFalse();
        title.Error!.Code.Should().Be(ChatThreadTitle.InvalidCode);
    }

    [Fact]
    public void A_title_of_120_characters_is_accepted_and_121_is_rejected()
    {
        ChatThreadTitle.Create(new string('ñ', ChatThreadTitle.MaxLength)).IsSuccess.Should().BeTrue();
        ChatThreadTitle.Create(new string('ñ', ChatThreadTitle.MaxLength + 1)).IsSuccess.Should().BeFalse();
    }
}
