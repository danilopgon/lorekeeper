using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Api.Modules.State.Domain;
using FluentAssertions;
using Integration.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using static Integration.Modules.State.StateApi;

namespace Integration.Modules.State;

/// <summary>The GM decides proposals and corrects the campaign's state (US-08; `06`, State).</summary>
public sealed class StateReviewTests : IAsyncLifetime
{
    private const string Unknown = "8a0f4a43-25e5-4a8f-9d1c-3c1d2a5f0b6e";

    private StateApi _api = null!;
    private string _campaignId = null!;

    public async Task InitializeAsync()
    {
        _api = await StateApi.StartAsync(useKestrel: true);
        _campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
    }

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task AProposalIsShownWithItsCitationAndAcceptedAsANewEntity()
    {
        var sourceId = await ProposeAsync("Mirela murió.", Change("Mirela Vos", "estado", "muerta"));

        var proposal = (await ProposalsAsync()).Should().ContainSingle().Subject;
        var citation = proposal["citation"]!;
        proposal.ToJsonString().Should().Be(new JsonObject
        {
            ["id"] = Id(proposal),
            ["entityName"] = "Mirela Vos",
            ["kind"] = "npc",
            ["key"] = "estado",
            ["value"] = "muerta",
            ["matchedEntity"] = null,
            ["previousValue"] = null,
            ["sessionNumber"] = 5,
            ["knowledgeStatus"] = "occurred",
            ["citation"] = citation.DeepClone(),
            ["createdAt"] = proposal["createdAt"]!.DeepClone()
        }.ToJsonString());
        citation.ToJsonString().Should().Be(new JsonObject
        {
            ["sourceId"] = sourceId,
            ["sourceTitle"] = "Crónica",
            ["headingPath"] = new JsonArray(),
            ["startLine"] = 1,
            ["endLine"] = 1,
            ["text"] = "Mirela murió.",
            ["sourceState"] = "available"
        }.ToJsonString());

        var entity = await AcceptAsync(proposal, new { entity = new { name = "Mirela Vos", kind = "npc" } });

        Names(entity).Should().Equal("Mirela Vos");
        var fact = Facts(entity).Should().ContainSingle().Subject;
        fact.ToJsonString().Should().Be(new JsonObject
        {
            ["id"] = Id(fact),
            ["key"] = "estado",
            ["value"] = "muerta",
            ["sessionNumber"] = 5,
            ["knowledgeStatus"] = "occurred",
            ["current"] = true,
            ["edited"] = false,
            ["review"] = null,
            ["citation"] = citation.DeepClone(),
            ["acceptedAt"] = fact["acceptedAt"]!.DeepClone()
        }.ToJsonString());
        (await ProposalsAsync()).Should().BeEmpty();
        (await GetAsync($"entities/{Id(entity)}")).ToJsonString().Should().Be(entity.ToJsonString());
        await ShouldFailAsync(HttpMethod.Post, AcceptUrl(proposal), new { entity = new { name = "Otra", kind = "npc" } }, HttpStatusCode.Conflict, "state_proposal_decided");
        await ShouldFailAsync(HttpMethod.Post, $"proposals/{Id(proposal)}/reject", null, HttpStatusCode.Conflict, "state_proposal_decided");
    }

    [Fact]
    public async Task AProposalMergedIntoAnEntityGivesItAnAliasAndLaterOnesMatchIt()
    {
        await ProposeAsync(
            "La posadera murió y vivía en el puerto.",
            Change("Mirela Vos", "oficio", "posadera"), Change("La posadera", "estado", "muerta"), Change("la posadera", "ubicación", "Puerto Gris"));
        var proposals = await ProposalsAsync();
        var mirela = await AcceptAsync(proposals[0], new { entity = new { name = "Mirela Vos", kind = "npc" } });
        (await ProposalsAsync()).Should().OnlyContain(proposal => proposal["matchedEntity"] == null);

        var merged = await AcceptAsync(
            proposals[1], new { entity = new { id = Id(mirela) }, key = " Estado  vital ", value = "herida" });

        Names(merged).Should().Equal("Mirela Vos", "La posadera");
        Facts(merged).Select(fact => (Text(fact, "key"), Text(fact, "value"), fact["edited"]!.GetValue<bool>()))
            .Should().Equal(("estado vital", "herida", true), ("oficio", "posadera", false));
        var last = (await ProposalsAsync()).Should().ContainSingle().Subject;
        last["matchedEntity"]!.ToJsonString().Should().Be(new JsonObject { ["id"] = Id(mirela), ["name"] = "Mirela Vos" }.ToJsonString());
        Names(await AcceptAsync(last, new { entity = new { id = Id(mirela) } })).Should().Equal(["Mirela Vos", "La posadera"], "it already has that alias");
    }

    [Fact]
    public async Task ANameOfAnotherEntityIsNotTakenAsAnAlias()
    {
        await ProposeAsync("Bren huyó. Bren llegó al puente.", Change("Bren", "estado", "huido"), Change("Bren", "ubicación", "el puente"));
        var proposals = await ProposalsAsync();
        await AcceptAsync(proposals[0], new { entity = new { name = "Bren", kind = "npc" } });

        var tomas = await AcceptAsync(proposals[1], new { entity = new { name = "Tomás", kind = "npc" } });

        Names(tomas).Should().Equal("Tomás");
    }

    [Fact]
    public async Task ALaterSessionSupersedesAndTheProposalShowsThePreviousValue()
    {
        var mirela = await AcceptNewAsync("Mirela Vos", "ubicación", "la posada", session: 3);
        await ProposeAsync("Mirela está en el puerto.", [Change("Mirela Vos", "ubicación", "el puerto")], session: 5);
        var later = (await ProposalsAsync()).Single();
        Text(later, "previousValue").Should().Be("la posada");

        var updated = await AcceptAsync(later, new { entity = new { id = Id(mirela) } });

        Facts(updated).Select(fact => (Text(fact, "value"), fact["current"]!.GetValue<bool>()))
            .Should().Equal(("el puerto", true), ("la posada", false));

        await NoContentAsync(HttpMethod.Delete, $"facts/{Id(Facts(updated)[0])}");
        Facts(await GetAsync($"entities/{Id(mirela)}")).Should().ContainSingle()
            .Which["current"]!.GetValue<bool>().Should().BeTrue("the earlier value is in force again");
    }

    [Fact]
    public async Task ARejectedProposalIsNotListedNorProposedAgain()
    {
        var sourceId = await ProposeAsync("Mirela murió.", Change("Mirela Vos", "estado", "muerta"));

        await NoContentAsync(HttpMethod.Post, $"proposals/{Id((await ProposalsAsync()).Single())}/reject");
        await _api.UpdateAsync(_campaignId, sourceId, "Mirela murió ayer.");
        await _api.ReconcileAsync();
        await _api.RunNextAsync();

        (await ProposalsAsync()).Should().BeEmpty();
        (await EntitiesAsync()).Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADeletedFactMayBeProposedAgainWithItsSourcesNewSession(bool withItsEntity)
    {
        var entity = await AcceptNewAsync("Mirela Vos", "oficio", "posadera");
        var sourceId = await ProposeAsync("Mirela murió.", Change("Mirela Vos", "estado", "muerta"));
        entity = await AcceptAsync((await ProposalsAsync()).Single(), new { entity = new { id = Id(entity) } });
        var fact = Facts(entity).Single(candidate => Text(candidate, "key") == "estado");
        await _api.EditAsync(_campaignId, sourceId, new { sessionNumber = 6 });
        await RunAgainAsync();
        (await ProposalsAsync()).Should().BeEmpty("the fact is still accepted");

        await NoContentAsync(HttpMethod.Delete, withItsEntity ? $"entities/{Id(entity)}" : $"facts/{Id(fact)}");
        await RunAgainAsync();

        var proposal = (await ProposalsAsync()).Should().ContainSingle().Subject;
        (Text(proposal, "value"), proposal["sessionNumber"]!.GetValue<int>()).Should().Be(("muerta", 6));

        async Task RunAgainAsync()
        {
            using var response = await RequestAsync(HttpMethod.Post, $"sources/{sourceId}/runs", null);
            response.StatusCode.Should().Be(HttpStatusCode.Accepted);
            (await _api.RunNextAsync()).Should().BeTrue();
        }
    }

    [Fact]
    public async Task ProposalsAcceptedBeforeTheLinkExistedAreLinkedByTheMigration()
    {
        var kept = await AcceptNewAsync("Mirela Vos", "estado", "muerta");
        var deleted = await AcceptNewAsync("Bren", "estado", "huido");
        await _api.QueryAsync(async db =>
        {
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync("InitialState");
            await db.Database.ExecuteSqlAsync($"DELETE FROM state_facts WHERE id = {Guid.Parse(Id(Facts(deleted).Single()))}");
            await migrator.MigrateAsync();
            return true;
        });

        var proposal = (await _api.QueryAsync(db => db.Proposals.AsNoTracking().ToListAsync())).Should().ContainSingle().Subject;
        proposal.AcceptedFactId.Should().Be(Guid.Parse(Id(Facts(kept).Single())));
    }

    [Theory]
    [InlineData("updated")]
    [InlineData("removed")]
    [InlineData("edited")]
    public async Task AStaleProposalIsNeitherListedNorDecided(string change)
    {
        var sourceId = await ProposeAsync("Mirela murió.", Change("Mirela Vos", "estado", "muerta"));
        var proposal = (await ProposalsAsync()).Single();

        await (change switch
        {
            "updated" => _api.UpdateAsync(_campaignId, sourceId, "Mirela vive."),
            "removed" => _api.RemoveAsync(_campaignId, sourceId),
            _ => _api.EditAsync(_campaignId, sourceId, new { sessionNumber = 6 })
        });

        (await ProposalsAsync()).Should().BeEmpty();
        await ShouldFailAsync(
            HttpMethod.Post, AcceptUrl(proposal), new { entity = new { name = "Mirela", kind = "npc" } }, HttpStatusCode.Conflict, "state_proposal_stale");
        await ShouldFailAsync(HttpMethod.Post, $"proposals/{Id(proposal)}/reject", null, HttpStatusCode.Conflict, "state_proposal_stale");
        (await EntitiesAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task AcceptingNamesEveryInvalidFieldAndChangesNothing()
    {
        await AcceptNewAsync("Bren", "estado", "huido");
        await ProposeAsync("Mirela murió.", Change("Mirela Vos", "estado", "muerta"));
        var proposal = (await ProposalsAsync()).Single();

        var problem = await ShouldFailAsync(
            HttpMethod.Post, AcceptUrl(proposal), new { entity = new { name = " ", kind = "dragon" }, key = "", value = new string('a', 301) },
            HttpStatusCode.BadRequest, "state_entity_name_invalid");
        problem["errors"]!.ToJsonString().Should().Be("""
            {"entity.name":["state_entity_name_invalid"],"entity.kind":["state_entity_kind_invalid"],"key":["state_fact_key_invalid"],"value":["state_fact_value_invalid"]}
            """);
        await ShouldFailAsync(HttpMethod.Post, AcceptUrl(proposal), new { }, HttpStatusCode.BadRequest, "state_entity_name_invalid");
        await ShouldFailAsync(HttpMethod.Post, AcceptUrl(proposal), new { entity = new { id = "nope" } }, HttpStatusCode.BadRequest, "state_entity_id_invalid");
        await ShouldFailAsync(HttpMethod.Post, AcceptUrl(proposal), new { entity = new { id = Unknown } }, HttpStatusCode.NotFound, "state_entity_not_found");
        await ShouldFailAsync(
            HttpMethod.Post, AcceptUrl(proposal), new { entity = new { name = "BREN", kind = "npc" } }, HttpStatusCode.Conflict, "state_entity_name_conflict");

        (await ProposalsAsync()).Should().ContainSingle();
        (await EntitiesAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task AnEntityIsRenamedReclassifiedAndDeleted()
    {
        var mirela = await AcceptNewAsync("Mirela Vos", "estado", "muerta");
        var bren = await AcceptNewAsync("Bren", "estado", "huido");
        var url = $"entities/{Id(mirela)}";

        var edited = await SendAsync(HttpMethod.Patch, url, new { name = " Mirela ", aliases = new[] { "Mirela Vos", "La posadera", "la POSADERA", "mirela" }, kind = "faction" });
        Names(edited).Should().Equal("Mirela", "Mirela Vos", "La posadera");
        Text(edited, "kind").Should().Be("faction");
        (await SendAsync(HttpMethod.Patch, url, new { })).ToJsonString().Should().Be(edited.ToJsonString());
        (await EntitiesAsync()).Select(Id).Should().Equal([Id(bren), Id(mirela)], "npcs come before factions");

        await ShouldFailAsync(HttpMethod.Patch, url, new { aliases = new[] { "bren" } }, HttpStatusCode.Conflict, "state_entity_name_conflict");
        var problem = await ShouldFailAsync(
            HttpMethod.Patch, url, new { name = "", aliases = new[] { "bien", null }, kind = "dragon" }, HttpStatusCode.BadRequest, "state_entity_name_invalid");
        problem["errors"]!.AsObject().Select(error => error.Key).Should().Equal("name", "aliases", "kind");
        Names(await SendAsync(HttpMethod.Patch, url, new { aliases = Array.Empty<string>() })).Should().Equal("Mirela");
        Names(await SendAsync(HttpMethod.Patch, $"entities/{Id(bren)}", new { aliases = new[] { "La posadera" } }))
            .Should().Equal(["Bren", "La posadera"], "the freed alias can be reused");

        await NoContentAsync(HttpMethod.Delete, url);
        (await EntitiesAsync()).Should().ContainSingle().Which["name"]!.GetValue<string>().Should().Be("Bren");
        (await _api.QueryAsync(db => db.Facts.CountAsync())).Should().Be(1);
        await ShouldFailAsync(HttpMethod.Delete, url, null, HttpStatusCode.NotFound, "state_entity_not_found");
    }

    [Fact]
    public async Task AFactIsCorrectedAndKeepsItsCitation()
    {
        var fact = Facts(await AcceptNewAsync("Mirela Vos", "estado", "muerta")).Single();
        var url = $"facts/{Id(fact)}";

        (await SendAsync(HttpMethod.Patch, url, new { value = " muerta " })).ToJsonString().Should().Be(fact.ToJsonString(), "nothing changed");

        var edited = await SendAsync(HttpMethod.Patch, url, new { value = "desaparecida" });
        Text(edited, "value").Should().Be("desaparecida");
        edited["edited"]!.GetValue<bool>().Should().BeTrue();
        edited["citation"]!.ToJsonString().Should().Be(fact["citation"]!.ToJsonString());
        var problem = await ShouldFailAsync(
            HttpMethod.Patch, url, new { key = new string('a', 61), value = "" }, HttpStatusCode.BadRequest, "state_fact_key_invalid");
        problem["errors"]!.AsObject().Select(error => error.Key).Should().Equal("key", "value");
    }

    [Fact]
    public async Task AFactWhoseSourceChangedIsFlaggedUntilTheGmKeepsIt()
    {
        var entity = await AcceptNewAsync("Mirela Vos", "estado", "muerta");
        var fact = Facts(entity).Single();
        var sourceId = fact["citation"]!["sourceId"]!.GetValue<string>();
        var keep = $"facts/{Id(fact)}/keep";
        await ShouldFailAsync(HttpMethod.Post, keep, null, HttpStatusCode.Conflict, "state_fact_not_flagged");

        await _api.UpdateAsync(_campaignId, sourceId, "Mirela murió ayer.");
        await ShouldBeAsync("source_updated", "updated");
        var kept = await SendAsync(HttpMethod.Post, keep, null);
        (kept["review"], Text(kept["citation"]!.AsObject(), "sourceState")).Should().Be((null, "updated"));
        await ShouldBeAsync(null, "updated");

        await _api.UpdateAsync(_campaignId, sourceId, "Mirela murió anteayer.");
        await ShouldBeAsync("source_updated", "updated");

        await _api.RemoveAsync(_campaignId, sourceId);
        await ShouldBeAsync("source_removed", "removed");
        (await SendAsync(HttpMethod.Post, keep, null))["review"].Should().BeNull();
        await ShouldBeAsync(null, "removed");
        await ShouldFailAsync(HttpMethod.Post, keep, null, HttpStatusCode.Conflict, "state_fact_not_flagged");

        async Task ShouldBeAsync(string? review, string sourceState)
        {
            var read = Facts(await GetAsync($"entities/{Id(entity)}")).Single();
            (read["review"]?.GetValue<string>(), Text(read["citation"]!.AsObject(), "sourceState")).Should().Be((review, sourceState));
        }
    }

    [Fact]
    public async Task AnotherCampaignsStateIsNotFound()
    {
        var entity = await AcceptNewAsync("Mirela Vos", "estado", "muerta");
        await ProposeAsync("Bren huyó.", Change("Bren", "estado", "huido"));
        var proposal = (await ProposalsAsync()).Single();
        var owner = _campaignId;
        _campaignId = await _api.CreateCampaignAsync("Marea de Sal");

        (await EntitiesAsync()).Should().BeEmpty();
        (await ProposalsAsync()).Should().BeEmpty();
        var requests = new (HttpMethod Method, string Url, object? Body, string Kind)[]
        {
            (HttpMethod.Get, $"entities/{Id(entity)}", null, "entity"),
            (HttpMethod.Patch, $"entities/{Id(entity)}", new { name = "Robada" }, "entity"),
            (HttpMethod.Delete, $"entities/{Id(entity)}", null, "entity"),
            (HttpMethod.Patch, $"facts/{Id(Facts(entity).Single())}", new { value = "viva" }, "fact"),
            (HttpMethod.Delete, $"facts/{Id(Facts(entity).Single())}", null, "fact"),
            (HttpMethod.Post, $"facts/{Id(Facts(entity).Single())}/keep", null, "fact"),
            (HttpMethod.Post, AcceptUrl(proposal), new { entity = new { name = "Bren", kind = "npc" } }, "proposal"),
            (HttpMethod.Post, $"proposals/{Id(proposal)}/reject", null, "proposal")
        };
        foreach (var (method, url, body, kind) in requests)
        {
            await ShouldFailAsync(method, url, body, HttpStatusCode.NotFound, $"state_{kind}_not_found");
            await ShouldFailAsync(method, url.Replace(url.Split('/')[1], "nope", StringComparison.Ordinal), body, HttpStatusCode.BadRequest, $"state_{kind}_id_invalid");
        }

        _campaignId = owner;
        (await EntitiesAsync()).Should().ContainSingle().Which.ToJsonString().Should().Be(entity.ToJsonString());
        (await ProposalsAsync()).Should().ContainSingle();

        _campaignId = Unknown;
        await ShouldFailAsync(HttpMethod.Get, "entities", null, HttpStatusCode.NotFound, "campaign_not_found");
        _campaignId = "nope";
        await ShouldFailAsync(HttpMethod.Get, "proposals", null, HttpStatusCode.BadRequest, "campaign_id_invalid");
    }

    [Fact]
    public async Task AProposalIsAcceptedOnceHoweverManyTimesItIsAsked()
    {
        await ProposeAsync("Mirela murió.", Change("Mirela Vos", "estado", "muerta"));
        var url = Url(AcceptUrl((await ProposalsAsync()).Single()));

        var responses = await Task.WhenAll(Enumerable.Range(1, 6).Select(index =>
            _api.Sources.Client.PostAsJsonAsync(url, new { entity = new { name = $"Mirela {index}", kind = "npc" } })));

        responses.Count(response => response.StatusCode == HttpStatusCode.OK).Should().Be(1);
        responses.Count(response => response.StatusCode == HttpStatusCode.Conflict).Should().Be(5);
        Array.ForEach(responses, response => response.Dispose());
        (await _api.QueryAsync(db => db.Facts.CountAsync())).Should().Be(1);
        (await EntitiesAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task EditsThatSwapNamesAtOnceNeverFailUnexpectedly()
    {
        string[] urls =
        [
            Url($"entities/{Id(await AcceptNewAsync("Mirela Vos", "estado", "muerta"))}"),
            Url($"entities/{Id(await AcceptNewAsync("Bren", "estado", "huido"))}")
        ];
        string[] aliases = ["uno", "dos"];

        for (var round = 0; round < 20; round++)
        {
            var responses = await Task.WhenAll(urls.Select((url, index) =>
                _api.Sources.Client.PatchAsJsonAsync(url, new { aliases = new[] { aliases[(index + round) % 2] } })));
            responses.Select(response => response.StatusCode).Should().OnlyContain(
                status => status == HttpStatusCode.OK || status == HttpStatusCode.Conflict);
            Array.ForEach(responses, response => response.Dispose());
        }
    }

    [Fact]
    public async Task ProposalsOfSeveralRunsFollowTheNotesOrder()
    {
        var paragraphs = Enumerable.Range(1, 12).Select(index => $"Parte {index}. " + string.Concat(Enumerable.Repeat("La marea sube. ", 110)));
        var sourceId = await ProposeAsync(string.Join("\n\n", paragraphs), Change("Mirela Vos", "estado", "muerta", fragmento: 2));
        _api.Reply = _ => Proposes(Change("Bren", "estado", "huido", fragmento: 1));
        using var response = await RequestAsync(HttpMethod.Post, $"sources/{sourceId}/runs", null);
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await _api.RunNextAsync()).Should().BeTrue();

        (await ProposalsAsync()).Select(proposal => proposal["citation"]!["startLine"]!.GetValue<int>())
            .Should().HaveCountGreaterThan(1).And.BeInAscendingOrder();
    }

    [Fact]
    public async Task AnEntityDeletedWhileTheModelReadsLeavesTheProposalUnmatched()
    {
        var mirela = await AcceptNewAsync("Mirela Vos", "oficio", "posadera");
        await _api.PublishAsync(_campaignId, "Mirela murió.");
        await _api.ReconcileAsync();
        _api.Reply = _ =>
        {
            using var response = _api.Sources.Client.DeleteAsync(Url($"entities/{Id(mirela)}")).GetAwaiter().GetResult();
            response.StatusCode.Should().Be(HttpStatusCode.NoContent);
            return Proposes(Change("Mirela Vos", "estado", "muerta"));
        };

        (await _api.RunNextAsync()).Should().BeTrue();

        (await _api.QueryAsync(db => db.Runs.Select(run => run.State).ToListAsync())).Should().OnlyContain(state => state == StateProposalRunState.Succeeded);
        (await ProposalsAsync()).Should().ContainSingle().Which["matchedEntity"].Should().BeNull();
    }

    [Fact]
    public async Task EachDecisionIsAnnounced()
    {
        var sourceId = await ProposeAsync("Mirela murió y Bren huyó.", Change("Mirela Vos", "estado", "muerta"), Change("Bren", "estado", "huido"));
        var proposals = await ProposalsAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var events = await SseStream.OpenAsync(_api.Sources.Client, Url("events"), timeout.Token);

        var entity = await AcceptAsync(proposals[0], new { entity = new { name = "Mirela Vos", kind = "npc" } });
        await NoContentAsync(HttpMethod.Post, $"proposals/{Id(proposals[1])}/reject");
        await SendAsync(HttpMethod.Patch, $"entities/{Id(entity)}", new { name = "Mirela" });
        await SendAsync(HttpMethod.Patch, $"facts/{Id(Facts(entity).Single())}", new { value = "viva" });
        await NoContentAsync(HttpMethod.Delete, $"facts/{Id(Facts(entity).Single())}");
        await NoContentAsync(HttpMethod.Delete, $"entities/{Id(entity)}");

        var sources = new List<string?>();
        for (var change = 0; change < 6; change++)
        {
            sources.Add((await events.ReadUntilAsync(_ => true, timeout.Token)).Data["sourceId"]?.GetValue<string>());
        }

        sources.Should().Equal(sourceId, sourceId, null, null, null, null);
    }

    private Task<string> ProposeAsync(string text, params object[] changes) => ProposeAsync(text, changes, session: 5);

    /// <summary>Publishes a source and runs its proposals.</summary>
    private async Task<string> ProposeAsync(string text, object[] changes, int session)
    {
        var sourceId = await _api.PublishAsync(_campaignId, text, sessionNumber: session);
        _api.Reply = _ => Proposes(changes);
        (await _api.ReconcileAsync()).Should().Be(1);
        (await _api.RunNextAsync()).Should().BeTrue();
        return sourceId;
    }

    private async Task<JsonObject> AcceptNewAsync(string name, string key, string value, int session = 5)
    {
        var sourceId = await ProposeAsync($"{name}: {key} {value}.", [Change(name, key, value)], session);
        var proposal = (await ProposalsAsync()).Single(candidate => candidate["citation"]!["sourceId"]!.GetValue<string>() == sourceId);
        return await AcceptAsync(proposal, new { entity = new { name, kind = "npc" } });
    }

    private Task<JsonObject> AcceptAsync(JsonObject proposal, object body) => SendAsync(HttpMethod.Post, AcceptUrl(proposal), body);

    private async Task<IReadOnlyList<JsonObject>> ProposalsAsync() => Objects(await GetAsync("proposals"), "proposals");

    private async Task<IReadOnlyList<JsonObject>> EntitiesAsync() => Objects(await GetAsync("entities"), "entities");

    private Task<JsonObject> GetAsync(string path) => SendAsync(HttpMethod.Get, path, null);

    private async Task<JsonObject> SendAsync(HttpMethod method, string path, object? body)
    {
        using var response = await RequestAsync(method, path, body);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    private async Task NoContentAsync(HttpMethod method, string path)
    {
        using var response = await RequestAsync(method, path, null);
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    private async Task<JsonObject> ShouldFailAsync(HttpMethod method, string path, object? body, HttpStatusCode status, string code)
    {
        using var response = await RequestAsync(method, path, body);
        var problem = (await response.Content.ReadFromJsonAsync<JsonObject>())!;
        (response.StatusCode, Text(problem, "code")).Should().Be((status, code), $"{method} {path}");
        return problem;
    }

    private async Task<HttpResponseMessage> RequestAsync(HttpMethod method, string path, object? body)
    {
        using var request = new HttpRequestMessage(method, Url(path)) { Content = body is null ? null : JsonContent.Create(body) };
        return await _api.Sources.Client.SendAsync(request);
    }

    private string Url(string path) => $"/api/campaigns/{_campaignId}/state/{path}";

    private static string AcceptUrl(JsonObject proposal) => $"proposals/{Id(proposal)}/accept";

    private static string Id(JsonObject item) => Text(item, "id");

    private static string Text(JsonObject item, string name) => item[name]!.GetValue<string>();

    private static IReadOnlyList<JsonObject> Facts(JsonObject entity) => Objects(entity, "facts");

    private static IEnumerable<string> Names(JsonObject entity) =>
        entity["aliases"]!.AsArray().Select(alias => alias!.GetValue<string>()).Prepend(Text(entity, "name"));

    private static IReadOnlyList<JsonObject> Objects(JsonObject parent, string name) =>
        parent[name]!.AsArray().Select(item => item!.AsObject()).ToList();
}
