using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Api.Modules.State.Domain;
using Api.Modules.State.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Modules.Chat;

/// <summary>Chat answers with the accepted facts of the campaign and cites them (US-08.6).</summary>
public sealed class ChatFactsTests : IAsyncLifetime
{
    private const string Note = "Tomás muere en el río.";
    private ChatApi _api = null!;
    private string _campaignId = null!;
    private string _sourceId = null!;

    public async Task InitializeAsync()
    {
        _api = await ChatApi.StartAsync();
        _campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        _sourceId = await _api.PublishAsync(_campaignId, "Sesión 2", Note);
    }

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task An_answer_cites_a_fact_with_the_note_it_was_accepted_from_and_keeps_it_when_the_fact_goes()
    {
        var factId = await AcceptAsync(_campaignId, "estado", "muerto en el río", edited: true);

        var events = await AskAsync(_campaignId);

        Prompt().Should().Contain("<dato id=\"F1\" entidad=\"Tomás\" clave=\"estado\" estado=\"canon\" sesion=\"2\">muerto en el río</dato>");
        var citation = events.Single(item => item.Name == "citation").Data["citation"]!;
        citation["fact"]!.ToJsonString().Should().Be(new JsonObject
        {
            ["factId"] = factId,
            ["entity"] = "Tomás",
            ["key"] = "estado",
            ["value"] = "muerto en el río",
            ["edited"] = true
        }.ToJsonString());
        (citation["sourceId"]!.GetValue<string>(), citation["text"]!.GetValue<string>(), citation["knowledgeStatus"]!.GetValue<string>())
            .Should().Be((_sourceId, Note, "occurred"));

        using var deleted = await _api.Client.DeleteAsync($"/api/campaigns/{_campaignId}/state/facts/{factId}");
        deleted.IsSuccessStatusCode.Should().BeTrue();
        var view = await _api.Client.GetFromJsonAsync<JsonObject>($"/api/campaigns/{_campaignId}/chat/citations/{citation["id"]!.GetValue<string>()}");
        view!["citation"]!.ToJsonString().Should().Be(citation.ToJsonString());
        view["sourceState"]!.GetValue<string>().Should().Be("available");
    }

    [Fact]
    public async Task A_fragment_of_the_notes_is_cited_without_a_fact()
    {
        var events = await AskAsync(_campaignId);

        Prompt().Should().NotContain("<dato");
        var citation = events.Single(item => item.Name == "citation").Data["citation"]!.AsObject();
        citation.ContainsKey("fact").Should().BeTrue();
        citation["fact"].Should().BeNull();
    }

    [Fact]
    public async Task A_fact_flagged_for_review_is_not_used_nor_replaced_by_an_earlier_value()
    {
        await AcceptAsync(_campaignId, "estado", "valor anterior", session: 1);
        await AcceptAsync(_campaignId, "estado", "valor marcado", versionId: Guid.NewGuid());

        await AskAsync(_campaignId);

        Prompt().Should().NotContain("<dato");
    }

    [Fact]
    public async Task Only_the_current_value_of_a_key_is_used()
    {
        await AcceptAsync(_campaignId, "estado", "valor anterior", session: 1);
        await AcceptAsync(_campaignId, "estado", "valor vigente");

        await AskAsync(_campaignId);

        Prompt().Should().Contain("valor vigente").And.NotContain("valor anterior");
    }

    [Fact]
    public async Task Facts_of_another_campaign_are_never_used()
    {
        await AcceptAsync(_campaignId, "estado", "valor ajeno");
        var other = await _api.CreateCampaignAsync("Otra");
        await _api.PublishAsync(other, "Sesión 2", "Tomás canta.");

        await AskAsync(other);

        Prompt().Should().NotContain("valor ajeno").And.NotContain("<dato");
    }

    private string Prompt() => _api.Chat.Prompts[^1].Turns[^1].Text;

    private async Task<IReadOnlyList<SseEvent>> AskAsync(string campaignId)
    {
        _api.Chat.Script = ScriptedChatModel.Reply("Tomás murió [F1].");
        var events = await _api.AskToEndAsync(campaignId, await _api.CreateThreadAsync(campaignId), "¿Está vivo Tomás?");
        events[^1].Name.Should().Be("turn-completed");
        return events;
    }

    /// <summary>Stores a fact of Tomás accepted from the note, as State does.</summary>
    private async Task<string> AcceptAsync(
        string campaignId, string key, string value, int session = 2, Guid? versionId = null, bool edited = false)
    {
        var campaign = Guid.Parse(campaignId);
        var now = DateTimeOffset.UtcNow;
        await using var scope = _api.Sources.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<StateDbContext>();
        var published = await db.Database
            .SqlQuery<Guid>($"SELECT published_version_id AS \"Value\" FROM sources WHERE id = {Guid.Parse(_sourceId)}").SingleAsync();
        var entity = await db.Set<StateEntity>().SingleOrDefaultAsync(candidate => candidate.CampaignId == campaign);
        if (entity is null)
        {
            entity = StateEntity.Create(campaign, StateEntityKind.Npc, "Tomás", [], now);
            db.Add(entity);
            await db.SaveChangesAsync();
        }

        var proposal = StateProposal.Create(
            new ProposalSource(campaign, Guid.Parse(_sourceId), versionId ?? published, session, StateKnowledgeStatus.Occurred),
            new ProposedChange("Tomás", StateEntityKind.Npc, key, value, null, new CitedFragment(Guid.NewGuid(), "Sesión 2", [], 1, 1, Note)),
            null,
            0,
            now);
        var fact = StateFact.Accept(entity, proposal, now, value: edited ? value : null);
        if (edited)
        {
            fact.Edit(null, "otro", now);
            fact.Edit(null, value, now);
        }

        db.Add(fact);
        await db.SaveChangesAsync();
        return fact.Id.ToString("D");
    }
}
