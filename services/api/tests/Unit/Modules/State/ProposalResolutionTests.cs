using Api.Modules.State.Application.Proposing;
using Api.Modules.State.Domain;
using FluentAssertions;

namespace Unit.Modules.State;

public sealed class ProposalResolutionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly ProposalSource Source = new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5, StateKnowledgeStatus.Occurred);
    private static readonly KnownEntity Mirela = new(Guid.NewGuid(), StateEntityKind.Npc, "Mirela Vos", ["la posadera"]);
    private static readonly KnownEntity Bren = new(Guid.NewGuid(), StateEntityKind.Npc, "Bren", []);

    [Fact]
    public void AProposalTakesItsSourcesVersionSessionAndStatusAndTheCitedFragment()
    {
        var change = Change("Tomás", "ubicación", "el puente");

        var proposal = Resolve([change]).Proposals.Should().ContainSingle().Subject;

        proposal.Should().BeEquivalentTo(new
        {
            Source.CampaignId,
            Source.SourceId,
            SourceVersionId = Source.VersionId,
            EntityName = "Tomás",
            Key = "ubicación",
            Value = "el puente",
            MatchedEntityId = (Guid?)null,
            change.Fragment,
            SessionNumber = 5,
            KnowledgeStatus = StateKnowledgeStatus.Occurred,
            State = StateProposalState.Pending,
            CreatedAt = Now
        });
    }

    [Theory]
    [InlineData("MIRELA VOS", null)]
    [InlineData("La Posadera", null)]
    [InlineData("la dueña", "Mirela Vos")]
    [InlineData("la dueña", "La posadera")]
    public void AProposalMatchesAnEntityByItsOwnNameOrByWhatTheModelSaysItIs(string name, string? coincide) =>
        Resolve([Change(name, "estado", "herida", coincide)]).Proposals.Should().ContainSingle().Which.MatchedEntityId.Should().Be(Mirela.Id);

    [Fact]
    public void TheModelsMatchCountsOnlyForAnOfferedEntity()
    {
        var resolution = ProposalResolution.Resolve(
            [Change("la dueña", "estado", "herida", "Mirela Vos")], [Bren], new StateKnowledge([Mirela, Bren], [], []), Source, Now);

        resolution.Proposals.Should().ContainSingle().Which.MatchedEntityId.Should().BeNull();
    }

    [Fact]
    public void TheProposalsOwnNameWinsOverTheModelsMatch() =>
        Resolve([Change("Bren", "estado", "herido", "Mirela Vos")]).Proposals.Should().ContainSingle().Which.MatchedEntityId.Should().Be(Bren.Id);

    [Fact]
    public void ARepeatWithinTheRunKeepsTheFirst()
    {
        var resolution = Resolve([
            Change("Mirela Vos", "estado", "Muerta"),
            Change("La posadera", "estado", "muerta"),
            Change("Mirela Vos", "ubicación", "Puerto Gris")]);

        resolution.Proposals.Select(proposal => (proposal.Value, proposal.Ordinal)).Should().Equal(("Muerta", 0), ("Puerto Gris", 1));
        resolution.Repeated.Should().Be(1);
    }

    [Fact]
    public void AFactAcceptedFromTheSameSourceIsNotProposedAgainEvenIfSuperseded()
    {
        var facts = new[] { Fact("ubicación", "Puerto Gris", 5, Source.SourceId), Fact("ubicación", "La Torre", 6, Guid.NewGuid()) };

        Resolve([Change("Mirela Vos", "ubicación", "puerto gris")], facts).Proposals.Should().BeEmpty();
    }

    [Fact]
    public void AnotherSourceMayRestoreASupersededValueButNotRepeatTheCurrentOne()
    {
        var facts = new[] { Fact("ubicación", "Puerto Gris", 3, Guid.NewGuid()), Fact("ubicación", "La Torre", 4, Guid.NewGuid()) };

        var resolution = Resolve([Change("Mirela Vos", "ubicación", "Puerto Gris"), Change("Mirela Vos", "ubicación", "La Torre")], facts);

        resolution.Proposals.Should().ContainSingle().Which.Value.Should().Be("Puerto Gris");
    }

    [Fact]
    public void TheCurrentFactIsTheLatestSessionThenCanonThenTheLastAccepted()
    {
        var knowledge = new StateKnowledge([Mirela],
        [
            Fact("estado", "viva", 4, Guid.NewGuid(), StateKnowledgeStatus.Canon),
            Fact("estado", "herida", 5, Guid.NewGuid(), StateKnowledgeStatus.Canon),
            Fact("estado", "muerta", 5, Guid.NewGuid(), StateKnowledgeStatus.Canon) with { AcceptedAt = Now.AddHours(1) },
            Fact("estado", "huida", 5, Guid.NewGuid()) with { AcceptedAt = Now.AddHours(2) }
        ], []);

        knowledge.CurrentFact(Mirela.Id, "estado")!.Value.Should().Be("muerta");
        knowledge.CurrentFact(Mirela.Id, "ubicación").Should().BeNull();
    }

    [Theory]
    [InlineData(StateProposalState.Rejected)]
    [InlineData(StateProposalState.Accepted)]
    public void ADecidedProposalOfTheSourceIsNeverProposedAgainFromAnyVersion(StateProposalState state)
    {
        var earlier = Earlier("Tomás", state) with { SourceVersionId = Guid.NewGuid(), SessionNumber = 4 };

        Resolve([Change("tomas", "estado", "Herido")], proposals: [earlier]).Proposals.Should().BeEmpty();
    }

    [Fact]
    public void ADecidedProposalStillCountsWhenItsNameBecameAnAlias()
    {
        var earlier = Earlier("la posadera", StateProposalState.Rejected);

        Resolve([Change("Mirela Vos", "estado", "herido")], proposals: [earlier]).Proposals.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "Mirela Vos")]
    public void ADecidedProposalStillCountsWhenTheModelMatchesItDifferently(bool wasMatched, string? coincide)
    {
        var earlier = Earlier("Mirela", StateProposalState.Rejected) with { MatchedEntityId = wasMatched ? Mirela.Id : null };

        Resolve([Change("Mirela", "estado", "herido", coincide)], proposals: [earlier]).Proposals.Should().BeEmpty();
    }

    [Fact]
    public void ARepeatWithinTheRunIsDroppedWhenOnlyOneOfThemIsMatched() =>
        Resolve([Change("Mirela", "estado", "herida", "Mirela Vos"), Change("Mirela", "estado", "herida")]).Proposals.Should().ContainSingle();

    [Fact]
    public void APendingProposalIsNotDuplicatedUnlessItIsStale()
    {
        var pending = Earlier("Tomás", StateProposalState.Pending);
        ProposedChange[] same = [Change("Tomás", "estado", "herido")];

        Resolve(same, proposals: [pending]).Proposals.Should().BeEmpty();
        Resolve(same, proposals: [pending with { SourceVersionId = Guid.NewGuid() }]).Proposals.Should().ContainSingle("the version changed");
        Resolve(same, proposals: [pending with { SessionNumber = 4 }]).Proposals.Should().ContainSingle("the session was corrected");
        Resolve(same, proposals: [pending with { KnowledgeStatus = StateKnowledgeStatus.Canon }]).Proposals.Should().ContainSingle("the status changed");
    }

    private static ProposalResolution Resolve(
        IReadOnlyList<ProposedChange> changes, IReadOnlyList<KnownFact>? facts = null, IReadOnlyList<EarlierProposal>? proposals = null) =>
        ProposalResolution.Resolve(changes, [Mirela, Bren], new StateKnowledge([Mirela, Bren], facts ?? [], proposals ?? []), Source, Now);

    private static ProposedChange Change(string name, string key, string value, string? coincide = null) =>
        new(name, StateEntityKind.Npc, key, value, coincide, new CitedFragment(Guid.NewGuid(), "Sesión 5", [], 1, 1, "texto"));

    private static KnownFact Fact(
        string key, string value, int session, Guid sourceId, StateKnowledgeStatus status = StateKnowledgeStatus.Occurred) =>
        new(Mirela.Id, key, value, session, status, Now, sourceId);

    private static EarlierProposal Earlier(string name, StateProposalState state) =>
        new(name, null, "estado", "herido", state, Source.VersionId, Source.SessionNumber, Source.KnowledgeStatus);
}
