using Api.Modules.State.Application.Proposing;
using Api.Modules.State.Domain;
using FluentAssertions;

namespace Unit.Modules.State;

public sealed class MentionedEntitiesTests
{
    private static readonly KnownEntity Mirela = Entity("Mirela Vos", "la posadera");
    private static readonly KnownEntity Ana = Entity("Ana");
    private static readonly KnownEntity Order = Entity("Orden del Alba");

    [Theory]
    [InlineData("MIRELA cerró la puerta.")]
    [InlineData("Habló con la posadera.")]
    public void AnEntityIsMentionedByAnyLongWordOfItsNamesWhateverItsCase(string text) =>
        MentionedEntities.In(text, [Mirela, Ana, Order]).Should().Equal(Mirela);

    [Theory]
    [InlineData("Ana llegó tarde.", true)]
    [InlineData("Anabel llegó tarde.", false)]
    [InlineData("La mañana fue larga.", false)]
    public void AShortNameIsMentionedOnlyAsAWholeWord(string text, bool mentioned) =>
        MentionedEntities.In(text, [Ana]).Should().HaveCount(mentioned ? 1 : 0);

    [Fact]
    public void AShortNameOfSeveralWordsNeedsThemTogether()
    {
        var entity = Entity("Ur Gal");

        MentionedEntities.In("Entraron en Ur Gal.", [entity]).Should().ContainSingle();
        MentionedEntities.In("Entraron en Ur-Gal.", [entity]).Should().ContainSingle("punctuation does not keep the words apart");
        MentionedEntities.In("Ur, lejos de Gal.", [entity]).Should().BeEmpty();
        MentionedEntities.In("Gal y Ur.", [entity]).Should().BeEmpty();
    }

    [Fact]
    public void TheMostMentionedComeFirstUpToTheLimit()
    {
        var many = Enumerable.Range(0, MentionedEntities.Limit + 5).Select(index => Entity($"Nombre{index:00}")).ToList();
        var text = string.Join(' ', many.Select(entity => entity.Name)) + " Nombre54 Nombre54";

        var mentioned = MentionedEntities.In(text, many);

        mentioned.Should().HaveCount(MentionedEntities.Limit);
        mentioned[0].Name.Should().Be("Nombre54");
    }

    private static KnownEntity Entity(string name, params string[] aliases) => new(Guid.NewGuid(), StateEntityKind.Npc, name, aliases);
}
