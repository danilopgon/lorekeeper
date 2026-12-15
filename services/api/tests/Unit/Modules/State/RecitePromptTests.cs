using Api.Modules.State.Application.ReciteStateFact;
using FluentAssertions;

namespace Unit.Modules.State;

public sealed class RecitePromptTests
{
    [Theory]
    [InlineData("""{"fragmento":3}""", 3)]
    [InlineData("""{"fragmento":"2"}""", 2)]
    [InlineData("```json\n{\"fragmento\": 0}\n```", 0)]
    [InlineData("""{"fragmento":null}""", 0)]
    [InlineData("3", null)]
    [InlineData("""{"otro":3}""", null)]
    [InlineData("""{"fragmento":""", null)]
    public void TheReplyNamesAFragmentOrNone(string reply, int? expected) => RecitePrompt.Parse(reply).Should().Be(expected);

    [Fact]
    public void TheRequestStatesTheFactAndNumbersTheNote()
    {
        var prompt = RecitePrompt.Prompt(RecitePrompt.Header("Mirela Vos", ["la posadera"], "estado", "muerta"), ["Uno.", "Dos."]);

        prompt.Instructions.Should().Be(RecitePrompt.Instructions);
        prompt.MaxOutputTokens.Should().Be(64);
        prompt.Turns.Should().ContainSingle().Which.Text.Should().Be(
            "Hecho: Mirela Vos (alias: la posadera), estado: muerta\n\nNota:\n[F1] Uno.\n[F2] Dos.\n");
    }
}
