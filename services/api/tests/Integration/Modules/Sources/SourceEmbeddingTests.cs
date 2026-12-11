using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Api.Common.Ai;
using Api.Modules.Sources.Application.SearchSources;
using Api.Modules.Sources.Infrastructure.Persistence;
using Api.SharedKernel;
using FluentAssertions;
using Integration.Common.Ai.Fakes;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Integration.Modules.Sources;

/// <summary>The embedding stage and semantic retrieval against PostgreSQL with pgvector (`05`, Vector retrieval).</summary>
public sealed class SourceEmbeddingTests : IAsyncLifetime
{
    private readonly SwitchableEmbeddingGenerator _embeddings = new();
    private SourcesApi _api = null!;

    public async Task InitializeAsync() =>
        _api = await SourcesApi.StartAsync(configureServices: services =>
            services.Replace(ServiceDescriptor.Singleton<IEmbeddingGenerator>(_embeddings)));

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task Publishing_embeds_every_chunk_after_the_source_is_available()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        var sourceId = (await _api.PasteAsync(campaignId, "Sesión 1", "Mirela atiende la barra.\n\nTomás cobra el peaje."))["id"]!.GetValue<string>();

        var source = await WaitForSemanticIndexAsync(campaignId, sourceId, "ready");

        source["availability"]!.GetValue<string>().Should().Be("available");
        source["semanticIndex"]!["errorCode"]!.Should().BeNull();
        await using var scope = _api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SourcesDbContext>();
        var embeddings = await db.Embeddings.ToListAsync();
        embeddings.Should().HaveCount(await db.Chunks.CountAsync());
        embeddings.Should().AllSatisfy(embedding =>
        {
            embedding.Model.Should().Be(FakeEmbeddingGenerator.ModelName);
            embedding.Dimensions.Should().Be(1024);
            embedding.CampaignId.Should().Be(Guid.Parse(campaignId));
        });
    }

    [Fact]
    public async Task Semantic_search_returns_only_the_campaigns_fragments_and_fills_the_limit()
    {
        const string sharedText = "Mirela atiende la barra de El Ancla.";
        var ash = await _api.CreateCampaignAsync("Ash Crown");
        var salt = await _api.CreateCampaignAsync("Salt Tide");
        var ashSource = await PublishEmbeddedAsync(ash, "Sesión 1", sharedText);
        await PublishEmbeddedAsync(ash, "Sesión 2", "Tomás cobra el peaje del puente.");
        await PublishEmbeddedAsync(ash, "Sesión 3", "La torre arde al amanecer.");
        var saltSource = await PublishEmbeddedAsync(salt, "Sesión 1", sharedText);

        var ashResults = await SearchSemanticallyAsync(ash, sharedText, limit: 2);
        var saltResults = await SearchSemanticallyAsync(salt, sharedText, limit: 10);

        ashResults.Should().HaveCount(2, "filtering by campaign must still fill the limit");
        ashResults[0].SourceId.Should().Be(ashSource, "the identical text is the nearest");
        ashResults[0].StartLine.Should().Be(1);
        saltResults.Should().ContainSingle().Which.SourceId.Should().Be(saltSource);
    }

    [Fact]
    public async Task Semantic_search_breaks_ties_at_the_limit_in_favour_of_newer_sources()
    {
        var campaignId = await _api.CreateCampaignAsync("Copias");
        const string copy = "El barquero cobra dos monedas.";
        var sources = new List<string>();
        for (var index = 1; index <= 6; index++)
        {
            sources.Add(await PublishEmbeddedAsync(campaignId, $"Copia {index}", copy));
        }

        var results = await SearchSemanticallyAsync(campaignId, copy, limit: 2);

        results.Select(result => result.SourceId).Should().Equal(sources[5], sources[4]);
    }

    [Fact]
    public async Task Semantic_search_reads_only_vectors_of_the_configured_model()
    {
        var campaignId = await _api.CreateCampaignAsync("Modelos");
        await PublishEmbeddedAsync(campaignId, "Sesión 1", "Mirela atiende la barra.");
        await using (var scope = _api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<SourcesDbContext>().Database
                .ExecuteSqlRawAsync("UPDATE source_chunk_embeddings SET model = 'another-model'");
        }

        (await SearchSemanticallyAsync(campaignId, "Mirela atiende la barra.")).Should().BeEmpty();
    }

    [Fact]
    public async Task A_removed_source_and_a_replaced_version_leave_no_semantic_results()
    {
        var campaignId = await _api.CreateCampaignAsync("Retiradas");
        var removed = await PublishEmbeddedAsync(campaignId, "Vieja", "El faro se apagó.");
        var updated = await PublishEmbeddedAsync(campaignId, "Cambiante", "La posada cierra al anochecer.");

        (await _api.Client.DeleteAsync($"/api/campaigns/{campaignId}/sources/{removed}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        using (var form = new MultipartFormDataContent { { new StringContent("La posada abre toda la noche."), "text" } })
        {
            (await _api.Client.PutAsync($"/api/campaigns/{campaignId}/sources/{updated}/content", form)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        }

        await _api.WaitForSourceAsync(campaignId, updated, source => source["processing"] is null && source["semanticIndex"]?["state"]?.GetValue<string>() == "ready");

        (await SearchSemanticallyAsync(campaignId, "El faro se apagó.")).Should().NotContain(result => result.SourceId == removed);
        (await SearchSemanticallyAsync(campaignId, "La posada cierra al anochecer.")).Should().ContainSingle()
            .Which.Text.Should().Be("La posada abre toda la noche.");
    }

    [Fact]
    public async Task A_provider_outage_fails_the_embedding_but_not_the_source_and_a_retry_recovers_it()
    {
        var campaignId = await _api.CreateCampaignAsync("Apagón");
        _embeddings.Failure = AiErrors.Unavailable;
        var sourceId = (await _api.PasteAsync(campaignId, "Sesión 1", "Tomás cobra tres monedas por cruzar."))["id"]!.GetValue<string>();

        var failed = await WaitForSemanticIndexAsync(campaignId, sourceId, "failed");

        failed["availability"]!.GetValue<string>().Should().Be("available");
        failed["processing"].Should().BeNull();
        failed["semanticIndex"]!["errorCode"]!.GetValue<string>().Should().Be("source_embedding_unavailable");
        failed["semanticIndex"]!["attempts"]!.GetValue<int>().Should().Be(3);
        var lexical = await _api.Client.GetFromJsonAsync<JsonObject>($"/api/campaigns/{campaignId}/sources/search?q=monedas");
        lexical!["results"]!.AsArray().Should().ContainSingle("lexical search never waits for embeddings");

        _embeddings.Failure = null;
        using var retry = await _api.Client.PostAsync($"/api/campaigns/{campaignId}/sources/{sourceId}/retry", null);
        retry.StatusCode.Should().Be(HttpStatusCode.Accepted);

        await WaitForSemanticIndexAsync(campaignId, sourceId, "ready");
        (await SearchSemanticallyAsync(campaignId, "Tomás cobra tres monedas por cruzar.")).Should().ContainSingle();
    }

    [Fact]
    public async Task A_rejected_request_fails_the_embedding_without_automatic_retries()
    {
        var campaignId = await _api.CreateCampaignAsync("Rechazo");
        _embeddings.Failure = AiErrors.Rejected;
        var sourceId = (await _api.PasteAsync(campaignId, "Sesión 1", "Texto"))["id"]!.GetValue<string>();

        var failed = await WaitForSemanticIndexAsync(campaignId, sourceId, "failed");

        failed["semanticIndex"]!["errorCode"]!.GetValue<string>().Should().Be("source_embedding_failed");
        failed["semanticIndex"]!["attempts"]!.GetValue<int>().Should().Be(1);
    }

    private async Task<string> PublishEmbeddedAsync(string campaignId, string title, string text)
    {
        var sourceId = (await _api.PasteAsync(campaignId, title, text))["id"]!.GetValue<string>();
        await WaitForSemanticIndexAsync(campaignId, sourceId, "ready");
        return sourceId;
    }

    private Task<JsonObject> WaitForSemanticIndexAsync(string campaignId, string sourceId, string state) =>
        _api.WaitForSourceAsync(campaignId, sourceId, source => source["semanticIndex"]?["state"]?.GetValue<string>() == state);

    private async Task<IReadOnlyList<SourceSearchResultDto>> SearchSemanticallyAsync(string campaignId, string question, int limit = 20)
    {
        await using var scope = _api.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<ISender>()
            .Send(new SearchSourcesSemanticallyQuery(Guid.Parse(campaignId), question, limit));
        return result.Value;
    }

    /// <summary>The deterministic fake, or a provider error while <see cref="Failure"/> is set.</summary>
    private sealed class SwitchableEmbeddingGenerator : IEmbeddingGenerator
    {
        private readonly FakeEmbeddingGenerator _fake = new();

        public Error? Failure { get; set; }

        public Task<Result<Embeddings>> GenerateAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken) =>
            Failure is { } failure ? Task.FromResult<Result<Embeddings>>(failure) : _fake.GenerateAsync(texts, cancellationToken);
    }
}
