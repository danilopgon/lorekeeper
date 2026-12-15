using Api.Modules.Sources.Domain;
using System.Net;
using System.Text.Json.Nodes;
using Api.Modules.Sources.Infrastructure.Ingestion;
using FluentAssertions;
using Integration.Common;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Modules.Sources;

public sealed class SourceEventsEndpointTests : IAsyncLifetime
{
    private SourcesApi _api = null!;

    public async Task InitializeAsync() => _api = await SourcesApi.StartAsync(runWorker: false, useKestrel: true);

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Theory]
    [InlineData("not-a-uuid", HttpStatusCode.BadRequest, "campaign_id_invalid")]
    [InlineData("8a0f4a43-25e5-4a8f-9d1c-3c1d2a5f0b6e", HttpStatusCode.NotFound, "campaign_not_found")]
    public async Task TheStreamAnswersCampaignErrorsAsProblemDetails(string campaignId, HttpStatusCode status, string code)
    {
        using var response = await _api.Client.GetAsync($"/api/campaigns/{campaignId}/sources/events");

        response.StatusCode.Should().Be(status);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        (await response.Content.ReadAsStringAsync()).Should().Contain(code);
    }

    [Fact]
    public async Task TheStreamFollowsAPastedSourceThroughProcessingAndRemovalWithoutOtherCampaignsEvents()
    {
        var campaignId = await _api.CreateCampaignAsync("Ash Crown");
        var otherCampaignId = await _api.CreateCampaignAsync("Iron Tide");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var events = await SseStream.OpenAsync(_api.Client, $"/api/campaigns/{campaignId}/sources/events", timeout.Token);

        events.ContentType.Should().Be("text/event-stream");

        await _api.PasteAsync(otherCampaignId, "Ajena", "Texto de otra campaña.");
        var sourceId = (await _api.PasteAsync(campaignId, "Mirela", "Mirela guarda el puente."))["id"]!.GetValue<string>();

        var accepted = await events.ReadUntilAsync(message => message.Name == "source-changed", timeout.Token);
        accepted.Data["processing"]!["state"]!.GetValue<string>().Should().Be("queued");
        var runner = _api.Services.GetRequiredService<SourceIngestionRunner>();
        while (await runner.RunNextAsync(IngestionJobKind.Process, timeout.Token))
        {
        }

        var published = await events.ReadUntilAsync(
            message => message.Name == "source-changed" && message.Data["availability"]!.GetValue<string>() == "available",
            timeout.Token);
        published.Data["id"]!.GetValue<string>().Should().Be(sourceId);

        using (var removal = await _api.Client.DeleteAsync($"/api/campaigns/{campaignId}/sources/{sourceId}"))
        {
            removal.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        var removed = await events.ReadUntilAsync(message => message.Name == "source-removed", timeout.Token);
        removed.Data.ToJsonString().Should().Be(new JsonObject { ["id"] = sourceId, ["campaignId"] = campaignId }.ToJsonString());

        events.Received.Should().OnlyContain(message => message.Data["campaignId"]!.GetValue<string>() == campaignId);
    }

    [Fact]
    public async Task AnIdleStreamSendsAPingComment()
    {
        var campaignId = await _api.CreateCampaignAsync("Ash Crown");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var events = await SseStream.OpenAsync(_api.Client, $"/api/campaigns/{campaignId}/sources/events", timeout.Token);

        (await events.ReadLineAsync(timeout.Token)).Should().Be(": ping");
    }
}
