using System.ComponentModel.DataAnnotations;
using Api.Modules.Chat.Application;
using FluentAssertions;

namespace Unit.Modules.Chat.Application;

public sealed class ChatOptionsTests
{
    [Fact]
    public void The_defaults_are_valid() => Errors(new ChatOptions()).Should().BeEmpty();

    [Theory]
    [InlineData("00:00:00")]
    [InlineData("-00:00:02")]
    [InlineData("50.00:00:00")]
    public void A_turn_timeout_a_timer_cannot_take_is_rejected(string timeout) =>
        Errors(new ChatOptions { TurnTimeout = TimeSpan.Parse(timeout, System.Globalization.CultureInfo.InvariantCulture) })
            .Should().ContainSingle().Which.MemberNames.Should().Equal(nameof(ChatOptions.TurnTimeout));

    [Fact]
    public void The_longest_timer_delay_is_accepted() =>
        Errors(new ChatOptions { TurnTimeout = ChatOptions.MaxTimerDelay, PingInterval = ChatOptions.MaxTimerDelay }).Should().BeEmpty();

    [Fact]
    public void A_ping_interval_of_zero_is_rejected() =>
        Errors(new ChatOptions { PingInterval = TimeSpan.Zero })
            .Should().ContainSingle().Which.MemberNames.Should().Equal(nameof(ChatOptions.PingInterval));

    private static List<ValidationResult> Errors(ChatOptions options) => [.. options.Validate(new ValidationContext(options))];
}
