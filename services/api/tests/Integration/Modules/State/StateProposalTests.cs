using Api.Modules.Sources.Infrastructure.Persistence;
using Api.Modules.State.Domain;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Integration.Modules.State.StateApi;

namespace Integration.Modules.State;

/// <summary>What a run stores, and the constraints that keep campaign state consistent (`03`, Campaign state).</summary>
public sealed class StateProposalTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    private StateApi _api = null!;
    private string _campaignId = null!;

    public async Task InitializeAsync()
    {
        _api = await StateApi.StartAsync();
        _campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
    }

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task ARunStoresCitedProposalsMatchedToTheCampaignsEntitiesAndChangesNoState()
    {
        var mirela = await AddEntityAsync(_campaignId, "Mirela Vos", "la posadera");
        var other = await _api.CreateCampaignAsync("Marea de Sal");
        await AddEntityAsync(other, "Tomás");
        // Short sections are merged into one chunk, so each one is long enough to be a fragment of its own.
        var padding = string.Concat(Enumerable.Repeat("La marea sube despacio. ", 50));
        var sourceId = await _api.Sources.ImportAsync(
            _campaignId, "sesion-5.md", $"# Puerto\n\nLa posadera murió. {padding}\n\n# Puente\n\nTomás cobra el peaje. {padding}", "Sesión 5");
        await _api.Sources.WaitUntilAvailableAsync(_campaignId, sourceId);
        await _api.EditAsync(_campaignId, sourceId, new { knowledgeStatus = "occurred", sessionNumber = 5 });
        _api.Reply = _ => Proposes(
            Change("La posadera", "Estado", "muerta"),
            Change("Tomás", "oficio", "cobrador del puente", fragmento: 2),
            Change("Tomás", "oficio", "nada", fragmento: 2));

        await ReconcileAndRunAsync();

        var proposals = await ProposalsAsync();
        proposals.Should().HaveCount(2);
        proposals.Should().AllSatisfy(proposal =>
        {
            proposal.CampaignId.Should().Be(Guid.Parse(_campaignId));
            proposal.SourceId.Should().Be(Guid.Parse(sourceId));
            proposal.State.Should().Be(StateProposalState.Pending);
            proposal.SessionNumber.Should().Be(5);
        });
        proposals[0].Should().BeEquivalentTo(new { Key = "estado", Value = "muerta", MatchedEntityId = (Guid?)mirela.Id });
        proposals[1].MatchedEntityId.Should().BeNull("the other campaign's Tomás is not this one's");

        await using var scope = _api.Sources.Services.CreateAsyncScope();
        var chunk = await scope.ServiceProvider.GetRequiredService<SourcesDbContext>().Chunks.SingleAsync(candidate => candidate.Ordinal == 1);
        proposals[1].Fragment.Should().BeEquivalentTo(
            new { ChunkId = chunk.Id, SourceTitle = "Sesión 5", HeadingPath = new[] { "Puente" }, chunk.StartLine, chunk.EndLine, chunk.Text });

        var prompt = _api.Chat.Prompts.Should().ContainSingle().Subject.Turns[0].Text;
        prompt.Should().Contain("- Mirela Vos (npc; alias: la posadera)").And.NotContain("- Tomás");
        (await _api.QueryAsync(db => db.Runs.SingleAsync())).State.Should().Be(StateProposalRunState.Succeeded);
        (await _api.QueryAsync(db => db.Facts.CountAsync())).Should().Be(0);
        (await _api.QueryAsync(db => db.Entities.CountAsync())).Should().Be(2);
    }

    [Fact]
    public async Task ANewVersionReplacesThePendingProposalsAndKeepsTheDecidedOnes()
    {
        var sourceId = await _api.PublishAsync(_campaignId, "Mirela murió y Bren huyó.");
        _api.Reply = _ => Proposes(Change("Mirela Vos", "estado", "muerta"), Change("Bren", "estado", "huido"));
        await ReconcileAndRunAsync();
        await _api.QueryAsync(async db =>
        {
            (await db.Proposals.SingleAsync(proposal => proposal.EntityName == "Bren")).Decide(StateProposalState.Rejected, Now);
            return await db.SaveChangesAsync();
        });

        await _api.UpdateAsync(_campaignId, sourceId, "Mirela murió, Bren huyó y Tomás vive.");
        _api.Reply = _ => Proposes(
            Change("Mirela Vos", "estado", "muerta"), Change("Bren", "estado", "huido"), Change("Tomás", "estado", "vivo"));
        await ReconcileAndRunAsync();

        var proposals = await ProposalsAsync();
        proposals.Where(proposal => proposal.State == StateProposalState.Pending).Select(proposal => proposal.EntityName)
            .Should().Equal("Mirela Vos", "Tomás");
        proposals.Should().ContainSingle(proposal => proposal.State == StateProposalState.Rejected).Which.EntityName.Should().Be("Bren");
        proposals.Where(proposal => proposal.State == StateProposalState.Pending).Select(proposal => proposal.SourceVersionId).Distinct().Should().ContainSingle();
    }

    [Fact]
    public async Task AnAcceptedFactIsNotProposedAgainAndItsKeyIsOffered()
    {
        var mirela = await AddEntityAsync(_campaignId, "Mirela Vos");
        var sourceId = await _api.PublishAsync(_campaignId, "Mirela murió.");
        await ReconcileAndRunAsync();
        await _api.QueryAsync(async db =>
        {
            var proposal = await db.Proposals.SingleAsync();
            proposal.Decide(StateProposalState.Accepted, Now);
            db.Facts.Add(StateFact.Accept(mirela, proposal, Now));
            return await db.SaveChangesAsync();
        });

        await _api.UpdateAsync(_campaignId, sourceId, "Mirela murió de noche.");
        await ReconcileAndRunAsync();

        (await ProposalsAsync()).Should().ContainSingle().Which.State.Should().Be(StateProposalState.Accepted);
        _api.Chat.Prompts[^1].Turns[0].Text.Should().Contain("Claves usadas: estado\n");
    }

    [Fact]
    public async Task ALongSourceIsReadInSeveralRequestsIntoOneRun()
    {
        var paragraphs = Enumerable.Range(1, 12).Select(index => $"Parte {index}. " + string.Concat(Enumerable.Repeat("La marea sube. ", 110)));
        await _api.PublishAsync(_campaignId, string.Join("\n\n", paragraphs));
        var request = 0;
        _api.Reply = _ => Proposes(Change($"Personaje {++request}", "estado", "vivo"));

        await ReconcileAndRunAsync();

        _api.Chat.Prompts.Should().HaveCountGreaterThan(1);
        var proposals = await ProposalsAsync();
        proposals.Should().HaveSameCount(_api.Chat.Prompts);
        proposals.Select(proposal => proposal.Fragment.StartLine).Should().BeInAscendingOrder().And.OnlyHaveUniqueItems("[F1] restarts in each request");
    }

    [Fact]
    public async Task TwoEntitiesOfACampaignCannotShareANameOrAliasInMatchForm()
    {
        await AddEntityAsync(_campaignId, "Mirela Vos", "La Posadera");
        var other = await _api.CreateCampaignAsync("Marea de Sal");

        var duplicate = () => AddEntityAsync(_campaignId, "la posadéra");

        (await duplicate.Should().ThrowAsync<DbUpdateException>()).Which.InnerException.Should().BeOfType<PostgresException>()
            .Which.ConstraintName.Should().Be("PK_state_entity_names");
        await AddEntityAsync(other, "La posadera");
    }

    [Fact]
    public async Task DeletingAnEntityDeletesItsFactsAndUnmatchesItsProposals()
    {
        var mirela = await AddEntityAsync(_campaignId, "Mirela Vos");
        await _api.PublishAsync(_campaignId, "Mirela murió.");
        await ReconcileAndRunAsync();
        await _api.QueryAsync(async db =>
        {
            db.Facts.Add(StateFact.Accept(mirela, await db.Proposals.SingleAsync(), Now));
            return await db.SaveChangesAsync();
        });

        await _api.QueryAsync(db => db.Entities.Where(entity => entity.Id == mirela.Id).ExecuteDeleteAsync());

        (await _api.QueryAsync(db => db.Facts.CountAsync())).Should().Be(0);
        (await ProposalsAsync()).Should().ContainSingle().Which.Should().BeEquivalentTo(
            new { MatchedEntityId = (Guid?)null, CampaignId = Guid.Parse(_campaignId) });
    }

    [Fact]
    public async Task AFactCannotBelongToAnEntityOfAnotherCampaign()
    {
        await AddEntityAsync(_campaignId, "Mirela Vos");
        await _api.PublishAsync(_campaignId, "Mirela murió.");
        await ReconcileAndRunAsync();
        var other = Guid.Parse(await _api.CreateCampaignAsync("Marea de Sal"));
        await _api.QueryAsync(async db =>
        {
            db.Facts.Add(StateFact.Accept(await db.Entities.SingleAsync(), await db.Proposals.SingleAsync(), Now));
            return await db.SaveChangesAsync();
        });

        var move = () => _api.QueryAsync(db => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE state_facts SET campaign_id = {other}"));
        var match = () => _api.QueryAsync(db => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE state_proposals SET campaign_id = {other}"));

        (await move.Should().ThrowAsync<PostgresException>()).Which.ConstraintName.Should().Be("fk_state_facts_entity");
        (await match.Should().ThrowAsync<PostgresException>()).Which.ConstraintName.Should().Be("fk_state_proposals_matched_entity");
    }

    private async Task ReconcileAndRunAsync()
    {
        (await _api.ReconcileAsync()).Should().Be(1);
        (await _api.RunNextAsync()).Should().BeTrue();
    }

    private Task<StateEntity> AddEntityAsync(string campaignId, string name, params string[] aliases) => _api.QueryAsync(async db =>
    {
        var entity = StateEntity.Create(Guid.Parse(campaignId), StateEntityKind.Npc, name, aliases, Now);
        db.Entities.Add(entity);
        await db.SaveChangesAsync();
        return entity;
    });

    private Task<List<StateProposal>> ProposalsAsync() =>
        _api.QueryAsync(db => db.Proposals.AsNoTracking().OrderBy(proposal => proposal.CreatedAt).ThenBy(proposal => proposal.Ordinal).ToListAsync());
}
