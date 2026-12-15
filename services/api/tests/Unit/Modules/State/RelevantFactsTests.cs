using Api.Modules.State.Application.FindStateEvidence;
using Api.Modules.State.Domain;
using FluentAssertions;

namespace Unit.Modules.State;

public sealed class RelevantFactsTests
{
    private static readonly Guid Campaign = Guid.NewGuid();
    private static readonly EntityFacts Mirela = Facts("Mirela Vos", ("ubicación", "Puerto Gris", 2), ("estado", "herida", 4));
    private static readonly EntityFacts Tomas = Facts("Tomás", ("ubicación", "la posada del Puerto", 3));

    [Theory]
    [InlineData("¿Cómo está Mirela?", "herida", "Puerto Gris")]
    [InlineData("¿Cuál es la ubicación de Mirela?", "Puerto Gris", "herida", "la posada del Puerto")]
    [InlineData("¿Quién está en la POSADA?", "la posada del Puerto")]
    [InlineData("¿Quién tiene la corona?")]
    public void Facts_of_named_entities_go_first_then_those_that_share_a_word(string question, params string[] values) =>
        RelevantFacts.In(question, [Tomas, Mirela]).Select(found => found.Fact.Value).Should().Equal(values);

    [Fact]
    public void Named_entities_take_turns_so_none_is_left_out()
    {
        var port = Facts("Puerto Gris", ("estado", "sitiado", 5), ("clima", "niebla", 4), ("gobierno", "el gremio", 3));
        var bren = Facts("Bren", ("ánimo", "cansado", 1));

        RelevantFacts.In("¿Está Bren en Puerto Gris?", [port, bren]).Select(found => found.Fact.Value)
            .Should().Equal("sitiado", "cansado", "niebla", "el gremio");
    }

    [Fact]
    public void A_common_word_does_not_bring_a_fact()
    {
        var order = Facts("Orden", ("lema", "todo sigue como desde entonces", 1));

        RelevantFacts.In("¿Cómo sigue todo desde la última sesión?", [order]).Should().BeEmpty();
    }

    private static EntityFacts Facts(string name, params (string Key, string Value, int Session)[] facts)
    {
        var entity = StateEntity.Create(Campaign, StateEntityKind.Npc, name, [], DateTimeOffset.UnixEpoch);
        return new EntityFacts(entity, [.. facts.Select(fact => StateFact.Accept(
            entity,
            StateProposal.Create(
                new ProposalSource(Campaign, Guid.NewGuid(), Guid.NewGuid(), fact.Session, StateKnowledgeStatus.Occurred),
                new ProposedChange(name, StateEntityKind.Npc, fact.Key, fact.Value, null, new CitedFragment(Guid.NewGuid(), "Crónica", [], 1, 1, fact.Value)),
                null,
                0,
                DateTimeOffset.UnixEpoch),
            DateTimeOffset.UnixEpoch))]);
    }
}
