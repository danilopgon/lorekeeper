using Api.Modules.Sources.Domain;
using FluentAssertions;

namespace Unit.Modules.Sources.Domain;

public sealed class SessionNumberTests
{
    [Theory]
    [InlineData("Sesión 3", 3)]
    [InlineData("sesion 12: el puerto", 12)]
    [InlineData("Notas de la SESIÓN 4", 4)]
    [InlineData("Sesión3", 3)]
    [InlineData("Ideas para la sesión 4 y la sesión 5", 4)]
    [InlineData("Sesión 0", 0)]
    public void TheFirstSessionInTheTitleIsProposed(string title, int expected) =>
        SessionNumber.Propose(title, frontmatter: null).Should().Be(expected);

    [Theory]
    [InlineData("Personajes")]
    [InlineData("Sesión")]
    [InlineData("Intersesión 3")]
    [InlineData("Sesión 12345")]
    [InlineData("Session 3")]
    [InlineData("Sesión ٣")]
    [InlineData("Sesión ３")]
    public void ATitleWithoutASessionProposesNone(string title) =>
        SessionNumber.Propose(title, frontmatter: null).Should().BeNull();

    [Fact]
    public void FrontmatterWinsOverTheTitle() =>
        SessionNumber.Propose("Sesión 3", "title: Notas\nsession: 7\ntags: [puerto]").Should().Be(7);

    [Theory]
    [InlineData("session: siete")]
    [InlineData("  session: 7")]
    [InlineData("sessions: 7")]
    [InlineData("session: 7 # nota")]
    [InlineData("session: ٧")]
    public void FrontmatterThatIsNotAPlainSessionFallsBackToTheTitle(string frontmatter) =>
        SessionNumber.Propose("Sesión 3", frontmatter).Should().Be(3);

    [Fact]
    public void FrontmatterWithCrlfLineEndingsIsRead() =>
        SessionNumber.Propose("Notas", "title: Notas\r\nsession: 5\r\n").Should().Be(5);

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(9999)]
    public void ValuesInRangeOrAbsentAreValid(int? value) =>
        SessionNumber.Parse(value).Value.Should().Be(value);

    [Theory]
    [InlineData(-1)]
    [InlineData(10000)]
    public void ValuesOutOfRangeAreInvalid(int value) =>
        SessionNumber.Parse(value).Error!.Code.Should().Be("source_session_number_invalid");

    [Theory]
    [InlineData("¿Qué pasó en la sesión 3?", new[] { 3 })]
    [InlineData("Compara la Sesion 2 con la sesión 10 y la sesión 2", new[] { 2, 10 })]
    [InlineData("¿Quién es Mirela?", new int[0])]
    [InlineData("la sesión 12345 no existe", new int[0])]
    public void A_question_names_sessions_by_number(string question, int[] sessions)
    {
        SessionNumber.Mentioned(question).Should().Equal(sessions);
    }
}
