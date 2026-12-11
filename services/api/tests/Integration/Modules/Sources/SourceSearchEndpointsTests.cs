using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using FluentAssertions;

namespace Integration.Modules.Sources;

public sealed class SourceSearchEndpointsTests : IAsyncLifetime
{
    private SourcesApi _api = null!;

    public async Task InitializeAsync() => _api = await SourcesApi.StartAsync();

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task Search_ignores_accents_and_inflection_and_returns_real_locators()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        var sourceId = await _api.ImportAsync(campaignId, "sesion-2.md", "# Sesión 2\n\nIntro.\n\n## El río\n\nTomás cobra tres monedas por cruzar.\n", "Sesión 2");
        await _api.WaitUntilAvailableAsync(campaignId, sourceId);

        var byAccent = await SearchAsync(campaignId, "sesion");
        var byInflection = await SearchAsync(campaignId, "moneda tomas");

        byAccent.Should().ContainSingle().Which["sourceId"]!.GetValue<string>().Should().Be(sourceId);
        var result = byInflection.Should().ContainSingle().Subject!.AsObject();
        result["sourceTitle"]!.GetValue<string>().Should().Be("Sesión 2");
        result["headingPath"]!.AsArray().Select(node => node!.GetValue<string>()).Should().Equal("Sesión 2", "El río");
        result["startLine"]!.GetValue<int>().Should().Be(5);
        result["endLine"]!.GetValue<int>().Should().Be(7);
        result["text"]!.GetValue<string>().Should().Contain("tres monedas");
    }

    [Fact]
    public async Task Search_ranks_fragments_with_more_of_the_words_first()
    {
        var campaignId = await _api.CreateCampaignAsync("Ranking");
        await PublishAsync(campaignId, "Solo Mirela", "Mirela atiende la barra.");
        await PublishAsync(campaignId, "Mirela y el precio", "Mirela cobra tres monedas por noche.");

        var results = await SearchAsync(campaignId, "¿Cuánto cobra Mirela por noche?");

        results.Select(result => result!["sourceTitle"]!.GetValue<string>()).Should().Equal("Mirela y el precio", "Solo Mirela");
    }

    [Fact]
    public async Task Search_never_returns_another_campaigns_fragments()
    {
        var ash = await _api.CreateCampaignAsync("Ash");
        var salt = await _api.CreateCampaignAsync("Salt");
        await PublishAsync(ash, "Posada", "Mirela es la posadera.");
        await PublishAsync(salt, "Barco", "Mirela es la capitana.");

        var results = await SearchAsync(salt, "Mirela");

        results.Should().ContainSingle().Which["sourceTitle"]!.GetValue<string>().Should().Be("Barco");
    }

    [Fact]
    public async Task Search_skips_removed_sources_and_reads_only_the_published_version()
    {
        var campaignId = await _api.CreateCampaignAsync("Versiones");
        var removed = await PublishAsync(campaignId, "Borrada", "El faro está apagado.");
        (await _api.Client.DeleteAsync($"/api/campaigns/{campaignId}/sources/{removed}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await SearchAsync(campaignId, "faro")).Should().BeEmpty();
        (await SearchAsync(campaignId, "el la de")).Should().BeEmpty("a query of stop words only matches nothing");
    }

    [Theory]
    [InlineData("", null, "source_search_query_invalid")]
    [InlineData("   ", null, "source_search_query_invalid")]
    [InlineData("faro", "0", "source_search_limit_invalid")]
    [InlineData("faro", "51", "source_search_limit_invalid")]
    public async Task Search_rejects_an_invalid_request(string query, string? limit, string code)
    {
        var campaignId = await _api.CreateCampaignAsync("Validación");
        var url = $"/api/campaigns/{campaignId}/sources/search?q={Uri.EscapeDataString(query)}" + (limit is null ? "" : $"&limit={limit}");

        using var response = await _api.Client.GetAsync(url);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<JsonObject>())!["code"]!.GetValue<string>().Should().Be(code);
    }

    [Fact]
    public async Task Search_rejects_a_query_longer_than_200_characters()
    {
        var campaignId = await _api.CreateCampaignAsync("Larga");

        using var response = await _api.Client.GetAsync($"/api/campaigns/{campaignId}/sources/search?q={new string('a', 201)}");

        (await response.Content.ReadFromJsonAsync<JsonObject>())!["code"]!.GetValue<string>().Should().Be("source_search_query_invalid");
    }

    [Fact]
    public async Task Text_returns_the_published_text_with_chunk_locators()
    {
        var campaignId = await _api.CreateCampaignAsync("Texto");
        var text = "# Sesión 1\n\nLlegan a la posada.\n";
        var sourceId = await _api.ImportAsync(campaignId, "sesion-1.md", text, "Sesión 1");
        await _api.WaitUntilAvailableAsync(campaignId, sourceId);

        var body = (await _api.Client.GetFromJsonAsync<JsonObject>($"/api/campaigns/{campaignId}/sources/{sourceId}/text"))!;

        body["text"]!.GetValue<string>().Should().Be(text);
        body["source"]!["id"]!.GetValue<string>().Should().Be(sourceId);
        var chunk = body["chunks"]!.AsArray().Should().ContainSingle().Subject!;
        chunk["startLine"]!.GetValue<int>().Should().Be(1);
        chunk["endLine"]!.GetValue<int>().Should().Be(3);
    }

    [Fact]
    public async Task Text_of_a_removed_source_or_another_campaigns_source_is_not_found()
    {
        var mine = await _api.CreateCampaignAsync("Mía");
        var other = await _api.CreateCampaignAsync("Otra");
        var sourceId = await PublishAsync(mine, "Nota", "Texto.");

        (await _api.Client.GetAsync($"/api/campaigns/{other}/sources/{sourceId}/text")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        await _api.Client.DeleteAsync($"/api/campaigns/{mine}/sources/{sourceId}");
        (await _api.Client.GetAsync($"/api/campaigns/{mine}/sources/{sourceId}/text")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private async Task<string> PublishAsync(string campaignId, string title, string text)
    {
        var sourceId = (await _api.PasteAsync(campaignId, title, text))["id"]!.GetValue<string>();
        await _api.WaitUntilAvailableAsync(campaignId, sourceId);
        return sourceId;
    }

    private async Task<JsonArray> SearchAsync(string campaignId, string query) =>
        (await _api.Client.GetFromJsonAsync<JsonObject>(
            $"/api/campaigns/{campaignId}/sources/search?q={Uri.EscapeDataString(query)}"))!["results"]!.AsArray();
}

public sealed class SourceTextUnpublishedTests : IAsyncLifetime
{
    private SourcesApi _api = null!;

    public async Task InitializeAsync() => _api = await SourcesApi.StartAsync(runWorker: false);

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task Text_of_a_source_never_published_is_a_conflict()
    {
        var campaignId = await _api.CreateCampaignAsync("En cola");
        var sourceId = (await _api.PasteAsync(campaignId, "Nota", "Texto."))["id"]!.GetValue<string>();

        using var response = await _api.Client.GetAsync($"/api/campaigns/{campaignId}/sources/{sourceId}/text");

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await response.Content.ReadFromJsonAsync<JsonObject>())!["code"]!.GetValue<string>().Should().Be("source_unpublished");
    }
}
