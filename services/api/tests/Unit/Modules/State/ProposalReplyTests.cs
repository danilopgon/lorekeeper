using Api.Modules.State.Application.Proposing;
using Api.Modules.State.Domain;
using FluentAssertions;

namespace Unit.Modules.State;

public sealed class ProposalReplyTests
{
    private static readonly CitedFragment[] Fragments =
    [
        new(Guid.NewGuid(), "Sesión 5", [], 1, 2, "Mirela murió."),
        new(Guid.NewGuid(), "Sesión 5", [], 4, 4, "Bren perdió la espada.")
    ];

    [Fact]
    public void AValidItemBecomesAChangeThatCitesItsFragment()
    {
        var reply = Parse("""{"entidad":" Mirela Vos ","tipo":"npc","clave":" Estado ","valor":"muerta","fragmento":2,"coincide":"La posadera"}""");

        reply!.Invalid.Should().Be(0);
        reply.Changes.Should().Equal(new ProposedChange("Mirela Vos", StateEntityKind.Npc, "estado", "muerta", "La posadera", Fragments[1]));
    }

    [Fact]
    public void TextAroundTheObjectIsIgnored() =>
        ProposalReply.Parse("```json\n{\"propuestas\":[]}\n```", Fragments).Should().NotBeNull();

    [Theory]
    [InlineData("No hay cambios.")]
    [InlineData("{\"propuestas\":[")]
    [InlineData("{\"propuestas\":[{]}")]
    [InlineData("{\"propuestas\":{}}")]
    [InlineData("{\"otra\":[]}")]
    [InlineData("} {")]
    public void AReplyWithoutTheListIsUnreadable(string reply) => ProposalReply.Parse(reply, Fragments).Should().BeNull();

    [Theory]
    [InlineData("\"texto\"")]
    [InlineData("null")]
    [InlineData("""{"entidad":"","tipo":"npc","clave":"estado","valor":"muerta","fragmento":1}""")]
    [InlineData("""{"entidad":"Mirela","tipo":"dragon","clave":"estado","valor":"muerta","fragmento":1}""")]
    [InlineData("""{"entidad":"Mirela","tipo":"npc","clave":" ","valor":"muerta","fragmento":1}""")]
    [InlineData("""{"entidad":"Mirela","tipo":"npc","clave":"estado","valor":null,"fragmento":1}""")]
    [InlineData("""{"entidad":"Mirela","tipo":"npc","clave":"estado","valor":"Desconocido","fragmento":1}""")]
    [InlineData("""{"entidad":"Mirela","tipo":"npc","clave":"estado","valor":"N/A","fragmento":1}""")]
    [InlineData("""{"entidad":"Mirela","tipo":"npc","clave":"estado","valor":"muerta","fragmento":0}""")]
    [InlineData("""{"entidad":"Mirela","tipo":"npc","clave":"estado","valor":"muerta","fragmento":3}""")]
    [InlineData("""{"entidad":"Mirela","tipo":"npc","clave":"estado","valor":"muerta"}""")]
    [InlineData("""{"entidad":"\ud800","tipo":"npc","clave":"estado","valor":"muerta","fragmento":1}""")]
    [InlineData("""{"entidad":"Mi\u0000rela","tipo":"npc","clave":"estado","valor":"muerta","fragmento":1}""")]
    public void AnInvalidItemIsDroppedAndCountedWithoutLosingTheOthers(string item)
    {
        var reply = Parse(item, """{"entidad":"Bren","tipo":"npc","clave":"estado","valor":"herido","fragmento":"2"}""");

        reply!.Invalid.Should().Be(1);
        reply.Changes.Should().ContainSingle().Which.EntityName.Should().Be("Bren", "a fragment number may come as text");
    }

    private static ProposalReply? Parse(params string[] items) =>
        ProposalReply.Parse($$"""{"propuestas":[{{string.Join(',', items)}}]}""", Fragments);
}
