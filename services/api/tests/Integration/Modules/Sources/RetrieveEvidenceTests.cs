using Api.Common.Ai;
using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.RetrieveEvidence;
using Api.Modules.Sources.Application.SearchSources;
using Api.SharedKernel;
using FluentAssertions;
using Integration.Common.Ai.Fakes;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Integration.Modules.Sources;

/// <summary>Fused retrieval for Chat against PostgreSQL with pgvector (`05`, Fusion).</summary>
public sealed class RetrieveEvidenceTests : IAsyncLifetime
{
    private readonly SwitchableEmbeddingGenerator _embeddings = new();
    private SourcesApi _api = null!;

    public async Task InitializeAsync() =>
        _api = await SourcesApi.StartAsync(configureServices: services =>
            services.Replace(ServiceDescriptor.Singleton<IEmbeddingGenerator>(_embeddings)));

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task Evidence_carries_what_a_citation_needs_from_its_source()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        var sourceId = await PublishAsync(campaignId, "Sesión 2", "Tomás muere en el río.", "ready");

        var evidence = (await RetrieveAsync(campaignId, "¿Dónde muere Tomás?")).Value;

        var chunk = evidence.Should().ContainSingle().Subject;
        chunk.SourceId.Should().Be(Guid.Parse(sourceId));
        chunk.SourceTitle.Should().Be("Sesión 2");
        chunk.SessionNumber.Should().Be(2);
        chunk.KnowledgeStatus.Should().Be(KnowledgeStatusDto.Unknown);
        chunk.SourceVersionId.Should().NotBeEmpty();
        chunk.PublishedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));
        (chunk.StartLine, chunk.EndLine, chunk.Text).Should().Be((1, 1, "Tomás muere en el río."));
    }

    [Fact]
    public async Task A_source_whose_vectors_failed_still_arrives_through_lexical_search()
    {
        var campaignId = await _api.CreateCampaignAsync("Recién subida");
        await PublishAsync(campaignId, "Sesión 1", "Mirela atiende la barra.", "ready");
        _embeddings.Failure = AiErrors.Rejected;
        var unembedded = await PublishAsync(campaignId, "Sesión 2", "El barquero cobra dos monedas.", "failed");
        _embeddings.Failure = null;

        var evidence = (await RetrieveAsync(campaignId, "¿Cuánto cobra el barquero?")).Value;

        evidence.Select(chunk => chunk.SourceId).Should().Contain(Guid.Parse(unembedded));
        evidence[0].SourceId.Should().Be(Guid.Parse(unembedded), "it is the only lexical match");
    }

    [Fact]
    public async Task A_question_the_provider_cannot_embed_fails_with_the_provider_error()
    {
        var campaignId = await _api.CreateCampaignAsync("Sin proveedor");
        await PublishAsync(campaignId, "Sesión 1", "Mirela atiende la barra.", "ready");
        _embeddings.Failure = AiErrors.Unavailable;

        var result = await RetrieveAsync(campaignId, "¿Quién atiende la barra?");

        result.Error.Should().Be(AiErrors.Unavailable);
    }

    [Fact]
    public async Task A_question_about_a_session_brings_that_sessions_fragments_first_and_only_from_its_campaign()
    {
        var ash = await _api.CreateCampaignAsync("Ash Crown");
        var salt = await _api.CreateCampaignAsync("Salt Tide");
        await PublishAsync(ash, "Sesión 1", "Llegan en carreta.", "ready");
        await PublishAsync(ash, "Sesión 2", "Cruzan el río.", "ready");
        var third = await PublishAsync(ash, "Sesión 3", "Abren la carta sellada.", "ready");
        await PublishAsync(ash, "Personajes", "Mirela es la posadera.", "ready");
        await PublishAsync(salt, "Sesión 3", "Zarpa el Albatros.", "ready");

        var evidence = (await RetrieveAsync(ash, "¿Qué pasó en la sesión 3?")).Value;

        evidence[0].SourceId.Should().Be(Guid.Parse(third));
        evidence.Should().OnlyContain(chunk => chunk.Text != "Zarpa el Albatros.");
    }

    [Fact]
    public async Task The_limit_applies_after_fusion()
    {
        var campaignId = await _api.CreateCampaignAsync("Muchas notas");
        for (var index = 1; index <= 5; index++)
        {
            await PublishAsync(campaignId, $"Nota {index}", $"Nota número {index} sobre el río.", "ready");
        }

        var evidence = (await RetrieveAsync(campaignId, "el río", limit: 3)).Value;

        evidence.Should().HaveCount(3);
        evidence.Select(chunk => chunk.ChunkId).Should().OnlyHaveUniqueItems();
    }

    private async Task<string> PublishAsync(string campaignId, string title, string text, string semanticState)
    {
        var sourceId = (await _api.PasteAsync(campaignId, title, text))["id"]!.GetValue<string>();
        await _api.WaitForSourceAsync(campaignId, sourceId, source => source["semanticIndex"]?["state"]?.GetValue<string>() == semanticState);
        return sourceId;
    }

    private async Task<Result<IReadOnlyList<RetrievedChunk>>> RetrieveAsync(string campaignId, string question, int limit = 20)
    {
        await using var scope = _api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>()
            .Send(new RetrieveEvidenceQuery(Guid.Parse(campaignId), question, limit));
    }

    private sealed class SwitchableEmbeddingGenerator : IEmbeddingGenerator
    {
        private readonly FakeEmbeddingGenerator _fake = new();

        public Error? Failure { get; set; }

        public Task<Result<Embeddings>> GenerateAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken) =>
            Failure is { } failure ? Task.FromResult<Result<Embeddings>>(failure) : _fake.GenerateAsync(texts, cancellationToken);
    }
}
