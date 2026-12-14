using Api.Modules.Chat.Domain;
using FluentAssertions;

namespace Unit.Modules.Chat.Domain;

public sealed class ChatTurnTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

    private static ChatTurn Start(ChatThread thread) =>
        ChatTurn.Start(thread, 1, ChatQuestion.Create("¿Quién es Mirela?").Value!, Now);

    [Fact]
    public void Asking_names_an_untitled_thread_and_moves_its_last_activity()
    {
        var thread = ChatThread.Create(Guid.NewGuid(), Now);

        thread.Asked(ChatQuestion.Create("¿Quién es Mirela?").Value!, Now.AddMinutes(1));
        thread.Asked(ChatQuestion.Create("¿Y Tomás?").Value!, Now.AddMinutes(2));

        thread.Title.Should().Be("¿Quién es Mirela?");
        thread.LastActivityAt.Should().Be(Now.AddMinutes(2));
    }

    [Fact]
    public void Only_a_failed_turn_can_be_retried_and_it_streams_again_with_nothing_kept()
    {
        var turn = Start(ChatThread.Create(Guid.NewGuid(), Now));
        turn.CanRetry.Should().BeFalse();

        turn.Streamed("Mirela atiende [1].");
        turn.Fail("ai_provider_unavailable", Now);
        turn.Retry();

        turn.State.Should().Be(ChatTurnState.Streaming);
        (turn.Answer, turn.ErrorCode, turn.CompletedAt, turn.Grounding, turn.Model).Should().Be((null, null, null, null, null));
        turn.Question.Should().Be("¿Quién es Mirela?");
        turn.Ordinal.Should().Be(1);
    }

    [Fact]
    public void A_finished_turn_takes_no_more_text()
    {
        var turn = Start(ChatThread.Create(Guid.NewGuid(), Now));
        turn.Complete("Mirela atiende [1].", ChatGrounding.Cited, [], "fake-chat", Now);

        turn.Invoking(finished => finished.Streamed("Más.")).Should().Throw<InvalidOperationException>();
        turn.Invoking(finished => finished.Retry()).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void A_completed_turn_keeps_the_citation_numbers_that_mark_a_contradiction()
    {
        var turn = Start(ChatThread.Create(Guid.NewGuid(), Now));
        turn.Contradiction.Should().BeEmpty();

        turn.Complete("Las notas se contradicen [1][2].", ChatGrounding.Cited, [1, 2], "fake-chat", Now);

        turn.Contradiction.Should().Equal(1, 2);
    }

    [Fact]
    public void A_limitation_cannot_mark_a_contradiction()
    {
        var turn = Start(ChatThread.Create(Guid.NewGuid(), Now));

        turn.Invoking(streaming => streaming.Complete("Las notas no lo dicen.", ChatGrounding.Limitation, [1, 2], "fake-chat", Now))
            .Should().Throw<ArgumentException>();
    }
}
