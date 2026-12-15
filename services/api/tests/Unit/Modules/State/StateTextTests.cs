using Api.Modules.State.Domain;
using FluentAssertions;

namespace Unit.Modules.State;

public sealed class StateTextTests
{
    [Theory]
    [InlineData("  Mirela Vos ", "mirela vos")]
    [InlineData("Sesión PEÑA", "sesion pena")]
    [InlineData("Tomás", "tomas")]
    public void TheMatchFormIgnoresCaseAccentsAndSurroundingSpace(string text, string expected) =>
        StateText.MatchForm(text).Should().Be(expected);

    [Fact]
    public void TheMatchFormSkipsCharactersThatCannotBeNormalised() =>
        StateText.MatchForm("Mirela\uFFFE Vos \uFFFF").Should().Be("mirela vos");

    [Theory]
    [InlineData("  Última   Ubicación ", "última ubicación")]
    [InlineData("estado\tactual", "estado actual")]
    public void AKeyIsLowerCaseWithSingleSpaces(string text, string expected) => StateText.ParseKey(text).Should().Be(expected);

    [Fact]
    public void TextsOutsideTheirLengthOrWithANullCharacterAreInvalid()
    {
        StateText.ParseName(new string('a', 120)).Should().NotBeNull();
        StateText.ParseName(new string('a', 121)).Should().BeNull();
        StateText.ParseKey(new string('a', 61)).Should().BeNull();
        StateText.ParseValue(new string('a', 301)).Should().BeNull();
        StateText.ParseValue("   ").Should().BeNull();
        StateText.ParseValue(null).Should().BeNull();
        StateText.ParseValue("a\0b").Should().BeNull();
    }
}
