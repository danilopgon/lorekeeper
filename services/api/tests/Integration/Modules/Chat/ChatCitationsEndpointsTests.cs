using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using Api.Common.Ai;
using FluentAssertions;

namespace Integration.Modules.Chat;

/// <summary>Opening a citation (`06`, Chat): the kept fragment with its source as it is now (US-04.2, US-04.9).</summary>
public sealed class ChatCitationsEndpointsTests : IAsyncLifetime
{
    private const string UnknownId = "00000000-0000-4000-8000-000000000001";
    private const string Notes = "# Puerto Gris\n\nTomás muere en el río.\n";
    private ChatApi _api = null!;

    public async Task InitializeAsync() => _api = await ChatApi.StartAsync();

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task A_citation_of_an_unchanged_source_is_available_and_links_to_the_cited_chunk()
    {
        var (campaignId, sourceId, citation) = await CiteNotesAsync();

        var view = await GetViewAsync(campaignId, citation["id"]!.GetValue<string>());

        view["citation"]!.ToJsonString().Should().Be(citation.ToJsonString());
        view["sourceState"]!.GetValue<string>().Should().Be("available");
        Location(view).Should().Be((sourceId, 1, 3));
        view["current"]!["chunkId"]!.GetValue<string>().Should().Be(await ChunkIdAtAsync(campaignId, sourceId, startLine: 1));
    }

    [Fact]
    public async Task A_citation_of_an_updated_source_keeps_its_text_and_links_to_the_same_heading()
    {
        var (campaignId, sourceId, citation) = await CiteNotesAsync();
        await UpdateAsync(campaignId, sourceId, "# Introducción\n\nResumen.\n\n# Puerto Gris\n\nTomás vive.\n");

        var view = await GetViewAsync(campaignId, citation["id"]!.GetValue<string>());

        view["sourceState"]!.GetValue<string>().Should().Be("updated");
        view["citation"]!["text"]!.GetValue<string>().Should().Be("# Puerto Gris\n\nTomás muere en el río.");
        Location(view).Should().Be((sourceId, 5, 7));
        view["current"]!["chunkId"]!.GetValue<string>().Should().Be(await ChunkIdAtAsync(campaignId, sourceId, startLine: 5));
    }

    [Fact]
    public async Task A_citation_whose_heading_is_gone_after_an_update_links_to_the_start_of_the_source()
    {
        var (campaignId, sourceId, citation) = await CiteNotesAsync();
        await UpdateAsync(campaignId, sourceId, "# Faro\n\nEl faro se apagó.\n");

        var view = await GetViewAsync(campaignId, citation["id"]!.GetValue<string>());

        view["sourceState"]!.GetValue<string>().Should().Be("updated");
        Location(view).Should().Be((sourceId, 1, 3));
    }

    [Fact]
    public async Task A_citation_of_a_removed_source_keeps_its_text_with_no_link()
    {
        var (campaignId, sourceId, citation) = await CiteNotesAsync();
        (await _api.Client.DeleteAsync($"/api/campaigns/{campaignId}/sources/{sourceId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var view = await GetViewAsync(campaignId, citation["id"]!.GetValue<string>());

        view["sourceState"]!.GetValue<string>().Should().Be("removed");
        view["current"].Should().BeNull();
        view["citation"]!.ToJsonString().Should().Be(citation.ToJsonString());
    }

    [Fact]
    public async Task A_citation_of_a_failed_turn_is_not_found()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        await _api.PublishAsync(campaignId, "Sesión 2", "Tomás muere en el río.");
        var threadId = await _api.CreateThreadAsync(campaignId);
        _api.Chat.Script = (_, cancellationToken) => FailsAfter("Tomás muere [F1]. Lo ", cancellationToken);

        var events = await _api.AskToEndAsync(campaignId, threadId, "¿Está vivo Tomás?");

        events.Select(item => item.Name).Should().Equal("turn-started", "citation", "answer-delta", "turn-failed");
        var citationId = events[1].Data["citation"]!["id"]!.GetValue<string>();
        await ShouldBeProblemAsync(await GetAsync(campaignId, citationId), HttpStatusCode.NotFound, "chat_citation_not_found");
    }

    [Fact]
    public async Task A_citation_of_a_turn_still_streaming_can_be_opened()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        await _api.PublishAsync(campaignId, "Sesión 2", "Tomás muere en el río.");
        var threadId = await _api.CreateThreadAsync(campaignId);
        var gate = new TaskCompletionSource();
        _api.Chat.Script = ScriptedChatModel.Gated(gate.Task, "Tomás muere [F1]. Lo ", "lloran.");

        await using var stream = await _api.AskAsync(campaignId, threadId, "¿Está vivo Tomás?");
        (await stream.ReadAsync()).Name.Should().Be("turn-started");
        var citation = await stream.ReadAsync();
        citation.Name.Should().Be("citation");

        var view = await GetViewAsync(campaignId, citation.Data["citation"]!["id"]!.GetValue<string>());
        view["sourceState"]!.GetValue<string>().Should().Be("available");

        gate.SetResult();
        (await stream.ReadToEndAsync())[^1].Name.Should().Be("turn-completed");
    }

    [Fact]
    public async Task A_citation_is_found_only_in_its_own_campaign()
    {
        var (_, _, citation) = await CiteNotesAsync();
        var otherCampaignId = await _api.CreateCampaignAsync("Otra campaña");

        await ShouldBeProblemAsync(
            await GetAsync(otherCampaignId, citation["id"]!.GetValue<string>()), HttpStatusCode.NotFound, "chat_citation_not_found");
    }

    [Fact]
    public async Task Invalid_and_unknown_ids_are_rejected_campaign_first()
    {
        var campaignId = await _api.CreateCampaignAsync("Vacía");

        await ShouldBeProblemAsync(await GetAsync(campaignId, "no-es-un-id"), HttpStatusCode.BadRequest, "chat_citation_id_invalid");
        await ShouldBeProblemAsync(await GetAsync(campaignId, UnknownId), HttpStatusCode.NotFound, "chat_citation_not_found");
        await ShouldBeProblemAsync(await GetAsync("no-es-un-id", "no-es-un-id"), HttpStatusCode.BadRequest, "campaign_id_invalid");
        await ShouldBeProblemAsync(await GetAsync(UnknownId, UnknownId), HttpStatusCode.NotFound, "campaign_not_found");
    }

    /// <summary>Imports one Markdown section and asks a question whose answer cites it.</summary>
    private async Task<(string CampaignId, string SourceId, JsonObject Citation)> CiteNotesAsync()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        var sourceId = await _api.Sources.ImportAsync(campaignId, "notas.md", Notes, "Notas");
        await WaitForIndexAsync(campaignId, sourceId);
        var threadId = await _api.CreateThreadAsync(campaignId);
        _api.Chat.Script = ScriptedChatModel.Reply("Tomás muere en el río [F1].");

        var events = await _api.AskToEndAsync(campaignId, threadId, "¿Está vivo Tomás?");

        events[^1].Name.Should().Be("turn-completed");
        var citation = events[^1].Data["turn"]!["citations"]!.AsArray().Should().ContainSingle().Which!.AsObject();
        citation["sourceId"]!.GetValue<string>().Should().Be(sourceId);
        return (campaignId, sourceId, citation);
    }

    private async Task UpdateAsync(string campaignId, string sourceId, string markdown)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(markdown));
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", "notas.md");
        (await _api.Client.PutAsync($"/api/campaigns/{campaignId}/sources/{sourceId}/content", form)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        await WaitForIndexAsync(campaignId, sourceId);
    }

    private Task WaitForIndexAsync(string campaignId, string sourceId) =>
        _api.Sources.WaitForSourceAsync(campaignId, sourceId, source =>
            source["availability"]!.GetValue<string>() == "available"
            && source["processing"] is null
            && source["semanticIndex"]?["state"]?.GetValue<string>() == "ready");

    private async Task<string> ChunkIdAtAsync(string campaignId, string sourceId, int startLine)
    {
        var text = (await _api.Client.GetFromJsonAsync<JsonObject>($"/api/campaigns/{campaignId}/sources/{sourceId}/text"))!;
        return text["chunks"]!.AsArray().Single(chunk => chunk!["startLine"]!.GetValue<int>() == startLine)!["id"]!.GetValue<string>();
    }

    private Task<HttpResponseMessage> GetAsync(string campaignId, string citationId) =>
        _api.Client.GetAsync($"/api/campaigns/{campaignId}/chat/citations/{citationId}");

    private async Task<JsonObject> GetViewAsync(string campaignId, string citationId)
    {
        using var response = await GetAsync(campaignId, citationId);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    private static (string SourceId, int StartLine, int EndLine) Location(JsonObject view)
    {
        var current = view["current"]!;
        return (current["sourceId"]!.GetValue<string>(), current["startLine"]!.GetValue<int>(), current["endLine"]!.GetValue<int>());
    }

    private static async IAsyncEnumerable<ChatStreamUpdate> FailsAfter(string delta, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        yield return new ChatTextDelta(delta);
        yield return new ChatStreamFailed(AiErrors.Unavailable);
    }

    private static async Task ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        using (response)
        {
            response.StatusCode.Should().Be(status);
            var problem = (await response.Content.ReadFromJsonAsync<JsonObject>())!;
            problem["code"]!.GetValue<string>().Should().Be(code, problem.ToJsonString());
        }
    }
}
