using Api.Modules.Chat.Application.Answering;
using Api.Modules.Chat.Domain;
using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.SearchSources;
using FluentAssertions;

namespace Unit.Modules.Chat.Application;

public sealed class AnswerStreamTests
{
    private static readonly IReadOnlyList<PackedFragment> Evidence = [Fragment(1), Fragment(2), Fragment(3), Fragment(4), Fragment(5)];

    [Fact]
    public void Markers_are_renumbered_by_first_appearance()
    {
        var (events, outcome) = Run("Mirela capitanea la Gaviota [F3]. Tomás murió en el río [F1][F3].");

        outcome.Answer.Should().Be("Mirela capitanea la Gaviota [1]. Tomás murió en el río [2][1].");
        outcome.Grounding.Should().Be(ChatGrounding.Cited);
        outcome.Citations.Select(citation => (citation.Number, citation.Fragment.Number)).Should().Equal((1, 3), (2, 1));
        Texts(events).Should().Equal("Mirela capitanea la Gaviota [1].", " Tomás murió en el río [2][1].");
    }

    [Fact]
    public void Each_citation_is_sent_before_the_first_text_that_shows_its_number()
    {
        var (events, _) = Run("Mirela capitanea la Gaviota [F2]. Tomás murió [F2][F4].");

        events.Select(Describe).Should().Equal("cite 1", "text Mirela capitanea la Gaviota [1].", "cite 2", "text  Tomás murió [1][2].");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(7)]
    public void A_reply_split_anywhere_streams_the_same_answer(int pieceLength)
    {
        const string reply = "Mirela capitanea la Gaviota [F12][F1]. ¿Y Tomás? Murió en el río [F2]. Fin sin cita.";
        var whole = Run(reply).Outcome;

        var pieces = Enumerable.Range(0, (reply.Length + pieceLength - 1) / pieceLength)
            .Select(index => reply.Substring(index * pieceLength, Math.Min(pieceLength, reply.Length - (index * pieceLength))));
        var (events, outcome) = Run(pieces.ToArray());

        outcome.Should().BeEquivalentTo(whole);
        Texts(events).Should().Equal("Mirela capitanea la Gaviota [1].", " Murió en el río [2].");
    }

    [Fact]
    public void Nothing_is_sent_until_the_sentence_is_known_to_have_ended()
    {
        var stream = new AnswerStream(Evidence);

        stream.Push("Mirela capitanea la Gaviota [F1].").Should().BeEmpty("the next text may still be a marker of this sentence");
        stream.Push(" [F").Should().BeEmpty();
        stream.Push("2]").Should().BeEmpty();
        Texts(stream.Push(" Tomás")).Should().Equal("Mirela capitanea la Gaviota [1]. [2]");
    }

    [Fact]
    public void Markers_after_a_full_stop_belong_to_the_sentence_before_them()
    {
        Run("Mirela capitanea la Gaviota. [F1] Tomás murió en el río. [F2]").Outcome.Answer
            .Should().Be("Mirela capitanea la Gaviota. [1] Tomás murió en el río. [2]");
    }

    [Fact]
    public void Markers_after_a_full_stop_open_the_next_sentence_when_the_text_goes_on_in_lowercase()
    {
        var outcome = Run("Las notas no lo dicen. [F1] menciona a Mirela en el puerto.").Outcome;

        outcome.Answer.Should().Be("Las notas no lo dicen. [1] menciona a Mirela en el puerto.");
        outcome.Grounding.Should().Be(ChatGrounding.Limitation);
    }

    [Fact]
    public void A_sentence_without_a_valid_marker_is_removed()
    {
        var outcome = Run("Mirela capitanea la Gaviota [F1]. Ya no es así. Tomás murió [F9].").Outcome;

        outcome.Answer.Should().Be("Mirela capitanea la Gaviota [1].");
        outcome.RemovedSentences.Should().Be(2);
        outcome.DroppedMarkers.Should().Be(1);
    }

    [Fact]
    public void A_marker_outside_the_evidence_is_dropped_from_a_kept_sentence()
    {
        var outcome = Run("Mirela capitanea la Gaviota [F9][F2] y el Albatros [F0].").Outcome;

        outcome.Answer.Should().Be("Mirela capitanea la Gaviota [1] y el Albatros.");
        outcome.DroppedMarkers.Should().Be(2);
        outcome.Citations.Should().ContainSingle().Which.Fragment.Number.Should().Be(2);
    }

    [Theory]
    [InlineData("F3 dice que Mirela capitanea la Gaviota [F1].", "F3 dice que Mirela capitanea la Gaviota [1].")]
    [InlineData("Está en notas[F2].md y en [F 3] [F1].", "Está en notas[1].md y en [F 3] [2].")]
    public void Only_bracketed_F_numbers_are_markers(string reply, string answer) =>
        Run(reply).Outcome.Answer.Should().Be(answer);

    [Fact]
    public void A_common_abbreviation_does_not_end_a_sentence()
    {
        var outcome = Run("El Sr. Valdés y la Dra. Ruiz llegan, p. ej. Mirela [F1]. Fin [F2].").Outcome;

        outcome.Answer.Should().Be("El Sr. Valdés y la Dra. Ruiz llegan, p. ej. Mirela [1]. Fin [2].");
        outcome.RemovedSentences.Should().Be(0);
    }

    [Fact]
    public void A_line_break_before_an_uppercase_letter_ends_a_sentence()
    {
        var outcome = Run("Mirela capitanea la Gaviota [F1]\nSin cita aquí\nTomás murió [F2]").Outcome;

        outcome.Answer.Should().Be("Mirela capitanea la Gaviota [1]\nTomás murió [2]");
        outcome.RemovedSentences.Should().Be(1);
    }

    [Fact]
    public void The_limitation_phrase_as_the_first_sentence_is_kept_without_a_marker()
    {
        var outcome = Run("Las notas no lo dicen. Mirela aparece en el puerto [F2].").Outcome;

        outcome.Answer.Should().Be("Las notas no lo dicen. Mirela aparece en el puerto [1].");
        outcome.Grounding.Should().Be(ChatGrounding.Limitation);
        outcome.Citations.Select(citation => (citation.Role, citation.Fragment.Number)).Should().Equal(
            (ChatCitationRole.Cited, 2), (ChatCitationRole.Closest, 1), (ChatCitationRole.Closest, 3), (ChatCitationRole.Closest, 4));
        outcome.Citations.Where(citation => citation.Role == ChatCitationRole.Closest).Should().OnlyContain(citation => citation.Number == null);
    }

    [Theory]
    [InlineData("Las notas no lo dicen, pero Mirela vive.")]
    [InlineData("las notas no lo dicen.")]
    public void Anything_else_without_a_marker_is_not_the_limitation_phrase(string reply)
    {
        var outcome = Run(reply + " Mirela capitanea la Gaviota [F1].").Outcome;

        outcome.Answer.Should().Be("Mirela capitanea la Gaviota [1].");
        outcome.Grounding.Should().Be(ChatGrounding.Cited);
        outcome.RemovedSentences.Should().Be(1);
    }

    [Fact]
    public void The_limitation_phrase_later_in_the_answer_is_an_uncited_sentence()
    {
        var outcome = Run("Mirela capitanea la Gaviota [F1]. Las notas no lo dicen.").Outcome;

        outcome.Answer.Should().Be("Mirela capitanea la Gaviota [1].");
        outcome.Grounding.Should().Be(ChatGrounding.Cited);
    }

    [Fact]
    public void An_answer_with_no_valid_marker_left_becomes_the_limitation_with_the_closest_fragments()
    {
        var (events, outcome) = Run("Mirela es probablemente la capitana. Lo sé por experiencia [F8].");

        outcome.Answer.Should().Be(AnswerStream.LimitationPhrase);
        outcome.Grounding.Should().Be(ChatGrounding.Limitation);
        outcome.Citations.Select(citation => citation.Fragment.Number).Should().Equal(1, 2, 3);
        events.Select(Describe).Should().Equal($"text {AnswerStream.LimitationPhrase}", "closest 1", "closest 2", "closest 3");
    }

    [Fact]
    public void An_empty_reply_becomes_the_limitation()
    {
        Run("   ").Outcome.Answer.Should().Be(AnswerStream.LimitationPhrase);
    }

    [Fact]
    public void A_limitation_with_fewer_uncited_fragments_returns_only_those()
    {
        var stream = new AnswerStream([Fragment(1), Fragment(2)]);
        stream.Push("Las notas no lo dicen. Mirela aparece [F2].");

        var (_, outcome) = stream.Complete();

        outcome.Citations.Where(citation => citation.Role == ChatCitationRole.Closest)
            .Select(citation => citation.Fragment.Number).Should().Equal(1);
    }

    [Fact]
    public void The_answer_so_far_is_what_has_been_sent()
    {
        var stream = new AnswerStream(Evidence);

        stream.Push("Mirela capitanea la Gaviota [F1]. Sin cita. Tomás");

        stream.Answer.Should().Be("Mirela capitanea la Gaviota [1].");
    }

    [Theory]
    [InlineData("¡Cuidado! Mirela miente [F1].", "Mirela miente [1].")]
    [InlineData("¿Mirela? Capitanea la Gaviota [F1]. ¿Y Tomás? Murió [F2]", "Capitanea la Gaviota [1]. Murió [2]")]
    public void Questions_and_exclamations_end_sentences(string reply, string answer) =>
        Run(reply).Outcome.Answer.Should().Be(answer);

    [Theory]
    [InlineData("Hola [F99999999999]. Mirela capitanea la Gaviota [F1].")]
    [InlineData("Hola [F2147483648]. Mirela capitanea la Gaviota [F1].")]
    [InlineData("Hola [F\u0661]. Mirela capitanea la Gaviota [F1].")]
    public void A_marker_number_that_is_not_a_fragment_never_breaks_the_answer(string reply)
    {
        var outcome = Run(reply).Outcome;

        outcome.Answer.Should().Be("Mirela capitanea la Gaviota [1].");
    }

    [Fact]
    public void Dropping_a_marker_never_leaves_a_new_one_behind()
    {
        var outcome = Run("Mirela capitanea la Gaviota [F2] [F[F99]1].").Outcome;

        outcome.Answer.Should().Be("Mirela capitanea la Gaviota [1].");
        outcome.Citations.Should().ContainSingle().Which.Fragment.Number.Should().Be(2);
        outcome.DroppedMarkers.Should().Be(2);
    }

    [Theory]
    [InlineData("Mirela capitanea la Gaviota [F1].\nTomás murió en el río [F2].", "Mirela capitanea la Gaviota [1].\nTomás murió en el río [2].")]
    [InlineData("Mirela capitanea la Gaviota [F1].\n\nTomás murió en el río [F2].", "Mirela capitanea la Gaviota [1].\n\nTomás murió en el río [2].")]
    [InlineData("Mirela capitanea la Gaviota [F1].\n\nSin cita.\n\nTomás murió [F2].", "Mirela capitanea la Gaviota [1].\n\nTomás murió [2].")]
    public void Line_breaks_between_sentences_are_kept(string reply, string answer)
    {
        Run(reply).Outcome.Answer.Should().Be(answer);
        Run([.. reply.Select(character => character.ToString())]).Outcome.Answer.Should().Be(answer);
    }

    [Fact]
    public void Each_list_item_needs_its_own_marker()
    {
        var outcome = Run("Hechos:\n- El barco se hundió [F1]\n- La reina murió\n1. Tomás vive [F2]").Outcome;

        outcome.Answer.Should().Be("- El barco se hundió [1]\n1. Tomás vive [2]");
        outcome.RemovedSentences.Should().Be(2);
    }

    [Theory]
    [InlineData("Las notas no lo dicen [F1]. Mirela aparece en el puerto [F2].")]
    [InlineData("Las notas no lo dicen. [F1] Mirela aparece en el puerto [F2].")]
    public void Where_its_marker_sits_does_not_change_the_limitation(string reply) =>
        Run(reply).Outcome.Grounding.Should().Be(ChatGrounding.Limitation);

    [Fact]
    public void A_cited_sentence_that_says_the_notes_contradict_each_other_marks_a_contradiction()
    {
        var outcome = Run("Las notas se contradicen sobre quién robó la corona [F3][F1]. Una nota culpa a Mirela [F3]. Otra a Tomás [F1].").Outcome;

        outcome.Answer.Should().StartWith("Las notas se contradicen sobre quién robó la corona [1][2].");
        outcome.Grounding.Should().Be(ChatGrounding.Cited);
        outcome.Contradiction.Should().Equal(1, 2);
    }

    [Theory]
    [InlineData("Mirela capitanea la Gaviota [F4]. LAS NOTAS SE CONTRADICEN: [F1] y [F2] no coinciden.")]
    [InlineData("Mirela capitanea la Gaviota [F4].\n- **Las notas se contradicen** [F1][F2].")]
    [InlineData("Mirela capitanea la Gaviota [F4].\n1. Las notas se contradicen [F1][F2].")]
    [InlineData("Mirela capitanea la Gaviota [F4]. Las notas se contradicen [F1][F2]")]
    [InlineData("Mirela capitanea la Gaviota [F4]. Las notas se contradícen sobre el río [F1][F2].")]
    public void The_phrase_marks_in_any_sentence_ignoring_case_accents_and_leading_signs(string reply) =>
        Run(reply).Outcome.Contradiction.Should().Equal(2, 3);

    [Theory]
    [InlineData("Las notas se contradicen sobre el río [F1].")]
    [InlineData("Las notas se contradicen sobre el río [F1][F1].")]
    [InlineData("Las notas se contradicen sobre el río [F1][F99].")]
    [InlineData("Las notas se contradicentes del río [F1][F2].")]
    [InlineData("Según el río, las notas se contradicen [F1][F2].")]
    public void A_sentence_without_the_phrase_or_two_distinct_valid_citations_does_not_mark(string reply)
    {
        var outcome = Run(reply).Outcome;

        outcome.Grounding.Should().Be(ChatGrounding.Cited);
        outcome.Contradiction.Should().BeEmpty();
    }

    [Fact]
    public void Several_marking_sentences_share_one_list_of_distinct_numbers()
    {
        var outcome = Run("Las notas se contradicen sobre el río [F2][F1]. Tomás murió [F5]. Las notas se contradicen sobre la corona [F1][F5][F3].").Outcome;

        outcome.Contradiction.Should().Equal(1, 2, 3, 4);
    }

    [Theory]
    [InlineData("[F1][F3]", new int[0])]
    [InlineData("[F1][F2][F3]", new[] { 1, 2 })]
    [InlineData("[F1][F4]", new int[0])]
    [InlineData("[F4][F5]", new[] { 1, 2 })]
    [InlineData("[F4][F5][F1]", new[] { 1, 2 })]
    [InlineData("[F1][F6]", new[] { 1, 2 })]
    [InlineData("[F3][F7]", new[] { 1, 2 })]
    [InlineData("[F3][F7][F6]", new int[0])]
    public void Preparation_beside_other_statuses_does_not_count_and_canon_against_other_statuses_is_superseding_not_a_contradiction(string markers, int[] contradiction)
    {
        IReadOnlyList<PackedFragment> evidence =
        [
            Fragment(1), Fragment(2), Fragment(3, KnowledgeStatusDto.Preparation),
            Fragment(4, KnowledgeStatusDto.Canon), Fragment(5, KnowledgeStatusDto.Canon), Fragment(6, KnowledgeStatusDto.Unknown),
            Fragment(7, KnowledgeStatusDto.Preparation)
        ];
        var stream = new AnswerStream(evidence);
        stream.Push($"Las notas se contradicen sobre el río {markers}.");

        stream.Complete().Outcome.Contradiction.Should().Equal(contradiction);
    }

    [Theory]
    [InlineData("[F1][F3]", new int[0], "the fact supersedes a note that is not newer")]
    [InlineData("[F1][F4]", new int[0], "a newer note supersedes the fact")]
    [InlineData("[F1][F5]", new int[0], "the fact supersedes canon that is not newer")]
    [InlineData("[F1][F6]", new int[0], "the fact supersedes a note of unknown status")]
    [InlineData("[F1][F3][F4]", new int[0], "only the newer note is left")]
    [InlineData("[F1][F4][F7]", new[] { 2, 3 }, "two newer notes disagree")]
    [InlineData("[F1][F2]", new[] { 1, 2 }, "two current facts disagree")]
    [InlineData("[F1][F2][F4]", new int[0], "the note is newer than one fact and older than the other")]
    [InlineData("[F1][F8]", new int[0], "an unplayed plan never contradicts")]
    public void A_fact_and_a_fragment_never_contradict_each_other(string markers, int[] contradiction, string because)
    {
        IReadOnlyList<PackedFragment> evidence =
        [
            Fact(1), Fact(2), Fragment(3), Fragment(4) with { NewerThan = [1] }, Fragment(5, KnowledgeStatusDto.Canon),
            Fragment(6, KnowledgeStatusDto.Unknown), Fragment(7) with { NewerThan = [1] }, Fragment(8, KnowledgeStatusDto.Preparation)
        ];
        var stream = new AnswerStream(evidence);
        stream.Push($"Las notas se contradicen sobre el río {markers}.");

        stream.Complete().Outcome.Contradiction.Should().Equal(contradiction, because);
    }

    [Fact]
    public void A_fact_is_never_one_of_the_closest_fragments()
    {
        var stream = new AnswerStream([Fact(1), Fragment(2)]);
        stream.Push("Las notas no lo dicen.");

        stream.Complete().Outcome.Citations.Select(citation => citation.Fragment.Number).Should().Equal(2);
    }

    [Fact]
    public void The_phrase_split_across_deltas_still_marks()
    {
        var outcome = Run("Las notas se ", "contradi", "cen sobre el río [F", "1][F2]. Fin [F1].").Outcome;

        outcome.Contradiction.Should().Equal(1, 2);
    }

    [Fact]
    public void A_limitation_never_marks_a_contradiction()
    {
        var outcome = Run("Las notas no lo dicen. Las notas se contradicen sobre el río [F1][F2].").Outcome;

        outcome.Grounding.Should().Be(ChatGrounding.Limitation);
        outcome.Contradiction.Should().BeEmpty();
    }

    private static (IReadOnlyList<AnswerEvent> Events, AnswerOutcome Outcome) Run(params string[] deltas)
    {
        var stream = new AnswerStream(Evidence);
        var events = deltas.SelectMany(stream.Push).ToList();
        var (last, outcome) = stream.Complete();
        events.AddRange(last);
        return (events, outcome);
    }

    private static IEnumerable<string> Texts(IEnumerable<AnswerEvent> events) => events.OfType<AnswerTextEvent>().Select(text => text.Text);

    private static string Describe(AnswerEvent answerEvent) => answerEvent switch
    {
        AnswerTextEvent text => $"text {text.Text}",
        AnswerCitationEvent { Citation.Role: ChatCitationRole.Closest } closest => $"closest {closest.Citation.Fragment.Number}",
        AnswerCitationEvent cited => $"cite {cited.Citation.Number}",
        _ => answerEvent.ToString()!
    };

    private static PackedFragment Fact(int number)
    {
        var source = Fragment(number).Chunk;
        return new PackedFragment(number, source, 2, "muerto", false) { Fact = new FactEvidence(Guid.NewGuid(), "Tomás", "estado", "muerto", false, default, source) };
    }

    private static PackedFragment Fragment(int number, KnowledgeStatusDto status = KnowledgeStatusDto.Occurred)
    {
        var chunk = new RetrievedChunk(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), $"Fuente {number}", status, null,
            ["Sección"], 1, 2, $"Texto {number}.");
        return new PackedFragment(number, chunk, 2, chunk.Text, false);
    }
}
