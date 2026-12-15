using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Api.Common.Ai;
using FluentAssertions;
using Integration.Common;
using Microsoft.EntityFrameworkCore;
using static Integration.Modules.State.StateApi;

namespace Integration.Modules.State;

/// <summary>What Sources shows about state proposals and the GM's action to ask for them (`06`, Proposal runs by source).</summary>
public sealed class StateSourcesEndpointsTests : IAsyncLifetime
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

    [Theory]
    [InlineData("occurred", 5, "yes")]
    [InlineData("canon", 5, "yes")]
    [InlineData("occurred", null, "no_session")]
    [InlineData("preparation", 5, "no")]
    [InlineData("unknown", null, "no")]
    public async Task ASourceSaysWhetherItCanPropose(string status, int? session, string proposable)
    {
        var sourceId = await _api.PublishAsync(_campaignId, "Mirela murió.", knowledgeStatus: status, sessionNumber: session);

        (await SourceAsync(sourceId)).ToJsonString().Should().Be(new JsonObject
        {
            ["sourceId"] = sourceId,
            ["proposable"] = proposable,
            ["publishedBytes"] = 14,
            ["estimatedNeurons"] = 130,
            ["run"] = null,
            ["pending"] = 0
        }.ToJsonString());
    }

    [Fact]
    public async Task ASourceUpTo200KbRunsOnRequestAndALargerOneIsRefused()
    {
        var largest = await _api.PublishAsync(_campaignId, new string('a', 200 * 1024), title: "Justa");
        var tooLarge = await _api.PublishAsync(_campaignId, new string('a', 200 * 1024 + 1), title: "Larga");

        (await SourceAsync(largest)).Should().Match<JsonObject>(source =>
            source["proposable"]!.GetValue<string>() == "yes"
            && source["estimatedNeurons"]!.GetValue<int>() == 4_940);
        (await SourceAsync(tooLarge))["proposable"]!.GetValue<string>().Should().Be("too_large");

        (await RequestAsync(largest)).Status.Should().Be(HttpStatusCode.Accepted);
        await ShouldFailAsync(_campaignId, tooLarge, HttpStatusCode.Conflict, "state_source_too_large");
    }

    [Fact]
    public async Task TheGmAsksForProposalsAndSeesTheRunAndItsPendingOnes()
    {
        var sourceId = await _api.PublishAsync(_campaignId, "Mirela murió.");

        var (status, queued) = await RequestAsync(sourceId);

        status.Should().Be(HttpStatusCode.Accepted);
        queued["run"]!.ToJsonString().Should().Be("""{"state":"queued","errorCode":null,"attempts":0}""");
        await ShouldFailAsync(_campaignId, sourceId, HttpStatusCode.Conflict, "state_run_in_progress");
        (await _api.ObserveAsync(_campaignId, sourceId)).Should().BeFalse("the observer must not queue the version the GM already asked for");
        (await _api.ReconcileAsync()).Should().Be(0);

        (await _api.RunNextAsync()).Should().BeTrue();
        var read = await SourceAsync(sourceId);
        read["run"]!["state"]!.GetValue<string>().Should().Be("succeeded");
        read["pending"]!.GetValue<int>().Should().Be(1);

        await _api.EditAsync(_campaignId, sourceId, new { sessionNumber = 6 });
        (await SourceAsync(sourceId))["pending"]!.GetValue<int>().Should().Be(0, "a proposal read with another session is stale");

        (await RequestAsync(sourceId)).Status.Should().Be(HttpStatusCode.Accepted);
        (await _api.RunNextAsync()).Should().BeTrue();
        (await SourceAsync(sourceId))["pending"]!.GetValue<int>().Should().Be(1);
        (await _api.QueryAsync(db => db.Proposals.SingleAsync())).SessionNumber.Should().Be(6);
    }

    [Fact]
    public async Task AFailedRunShowsItsCodeAndStartsAgainWithItsAttemptsRestarted()
    {
        var sourceId = await _api.PublishAsync(_campaignId, "Mirela murió.");
        await RequestAsync(sourceId);
        _api.Reply = _ => AiErrors.Unavailable;
        while (await _api.RunNextAsync())
        {
        }

        (await SourceAsync(sourceId))["run"]!.ToJsonString().Should().Be("""{"state":"failed","errorCode":"state_proposals_unavailable","attempts":3}""");

        (await RequestAsync(sourceId)).Source["run"]!.ToJsonString().Should().Be("""{"state":"queued","errorCode":null,"attempts":0}""");
    }

    [Fact]
    public async Task ASourcePublishedBeforeStateWasEnabledProposesOnRequest()
    {
        var sourceId = await _api.PublishAsync(_campaignId, "Mirela murió.");
        await _api.QueryAsync(db => db.Database.ExecuteSqlRawAsync("UPDATE state_activation SET enabled_at = now() + interval '1 hour'"));
        (await _api.ReconcileAsync()).Should().Be(0);

        (await RequestAsync(sourceId)).Status.Should().Be(HttpStatusCode.Accepted);
        (await _api.RunNextAsync()).Should().BeTrue();

        (await SourceAsync(sourceId))["pending"]!.GetValue<int>().Should().Be(1);
    }

    [Fact]
    public async Task AnUnpublishedSourceCannotProposeYet()
    {
        var sourceId = await _api.PublishAsync(_campaignId, "Mirela murió.");
        await _api.QueryAsync(db => db.Database.ExecuteSqlRawAsync("UPDATE sources SET published_version_id = NULL, last_published_at = NULL"));

        (await SourceAsync(sourceId)).ToJsonString().Should().Be(new JsonObject
        {
            ["sourceId"] = sourceId,
            ["proposable"] = "not_published",
            ["publishedBytes"] = null,
            ["estimatedNeurons"] = null,
            ["run"] = null,
            ["pending"] = 0
        }.ToJsonString());
        await ShouldFailAsync(_campaignId, sourceId, HttpStatusCode.Conflict, "state_source_not_proposable");
    }

    [Fact]
    public async Task ANewVersionStartsWithoutTheRunOfTheOneItReplaced()
    {
        var sourceId = await _api.PublishAsync(_campaignId, "Mirela murió.");
        await RequestAsync(sourceId);
        await _api.RunNextAsync();

        await _api.UpdateAsync(_campaignId, sourceId, "Mirela vive.");

        (await SourceAsync(sourceId)).Should().Match<JsonObject>(source => source["run"] == null && source["pending"]!.GetValue<int>() == 0);
    }

    [Fact]
    public async Task SourcesThatCannotProposeAndUnknownOnesAreRefused()
    {
        var prepared = await _api.PublishAsync(_campaignId, "Mirela morirá.", knowledgeStatus: "preparation");
        var timeless = await _api.PublishAsync(_campaignId, "Mirela murió.", sessionNumber: null);
        var removed = await _api.PublishAsync(_campaignId, "Bren murió.");
        await _api.RemoveAsync(_campaignId, removed);
        var other = await _api.CreateCampaignAsync("Marea de Sal");
        var foreign = await _api.PublishAsync(other, "Tomás murió.");

        await ShouldFailAsync(_campaignId, prepared, HttpStatusCode.Conflict, "state_source_not_proposable");
        await ShouldFailAsync(_campaignId, timeless, HttpStatusCode.Conflict, "state_source_not_proposable");
        await ShouldFailAsync(_campaignId, removed, HttpStatusCode.NotFound, "source_not_found");
        await ShouldFailAsync(_campaignId, foreign, HttpStatusCode.NotFound, "source_not_found");
        await ShouldFailAsync(_campaignId, "no", HttpStatusCode.BadRequest, "source_id_invalid");
        await ShouldFailAsync("no", "no", HttpStatusCode.BadRequest, "campaign_id_invalid");
        await ShouldFailAsync(Unknown, foreign, HttpStatusCode.NotFound, "campaign_not_found");
        (await ListAsync()).Select(source => source!["sourceId"]!.GetValue<string>()).Should().BeEquivalentTo([prepared, timeless]);
        (await _api.QueryAsync(db => db.Runs.CountAsync())).Should().Be(0);
    }

    [Theory]
    [InlineData("sources")]
    [InlineData("events")]
    public async Task ReadsAnswerCampaignErrorsAsProblemDetails(string route)
    {
        await ShouldBeProblemAsync(await _api.Sources.Client.GetAsync($"/api/campaigns/no/state/{route}"), HttpStatusCode.BadRequest, "campaign_id_invalid");
        await ShouldBeProblemAsync(await _api.Sources.Client.GetAsync($"/api/campaigns/{Unknown}/state/{route}"), HttpStatusCode.NotFound, "campaign_not_found");
    }

    [Fact]
    public async Task TheEventStreamAnnouncesEachStepOfItsCampaignsRuns()
    {
        var sourceId = await _api.PublishAsync(_campaignId, "Mirela murió.");
        var other = await _api.CreateCampaignAsync("Marea de Sal");
        var foreign = await _api.PublishAsync(other, "Tomás murió.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var events = await SseStream.OpenAsync(_api.Sources.Client, $"/api/campaigns/{_campaignId}/state/events", timeout.Token);

        (await _api.ObserveAsync(other, foreign)).Should().BeTrue();
        await RequestAsync(sourceId);
        while (await _api.RunNextAsync())
        {
        }

        // Asked for, being read and finished.
        for (var step = 0; step < 3; step++)
        {
            var message = await events.ReadUntilAsync(_ => true, timeout.Token);
            message.Name.Should().Be("state-changed");
            message.Data.ToJsonString().Should().Be(new JsonObject { ["campaignId"] = _campaignId, ["sourceId"] = sourceId }.ToJsonString());
        }
    }

    [Fact]
    public async Task TheEventStreamAnnouncesAutomaticRunsAndTheOnesThatCrashed()
    {
        var observed = await _api.PublishAsync(_campaignId, "Mirela murió.");
        var reconciled = await _api.PublishAsync(_campaignId, "Bren murió.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var events = await SseStream.OpenAsync(_api.Sources.Client, $"/api/campaigns/{_campaignId}/state/events", timeout.Token);

        (await _api.ObserveAsync(_campaignId, observed)).Should().BeTrue();
        (await events.ReadUntilAsync(_ => true, timeout.Token)).Data["sourceId"]!.GetValue<string>().Should().Be(observed);

        (await _api.ReconcileAsync()).Should().Be(1);
        (await events.ReadUntilAsync(_ => true, timeout.Token)).Data["sourceId"]!.GetValue<string>().Should().Be(reconciled);

        await _api.QueryAsync(db => db.Database.ExecuteSqlRawAsync(
            "UPDATE state_proposal_runs SET state = 'processing', attempts = 3, claim_id = gen_random_uuid(), lease_expires_at = now() - interval '1 hour'"));
        (await _api.RunNextAsync()).Should().BeFalse();
        var crashed = new[] { await events.ReadUntilAsync(_ => true, timeout.Token), await events.ReadUntilAsync(_ => true, timeout.Token) };
        crashed.Select(message => message.Data["sourceId"]!.GetValue<string>()).Should().BeEquivalentTo([observed, reconciled]);
    }

    private async Task<JsonArray> ListAsync() =>
        (await _api.Sources.Client.GetFromJsonAsync<JsonObject>($"/api/campaigns/{_campaignId}/state/sources"))!["sources"]!.AsArray();

    private async Task<JsonObject> SourceAsync(string sourceId) =>
        (await ListAsync()).Single(source => source!["sourceId"]!.GetValue<string>() == sourceId)!.AsObject();

    private async Task<(HttpStatusCode Status, JsonObject Source)> RequestAsync(string sourceId)
    {
        using var response = await _api.Sources.Client.PostAsync(RunsUrl(_campaignId, sourceId), null);
        return (response.StatusCode, (await response.Content.ReadFromJsonAsync<JsonObject>())!);
    }

    private async Task ShouldFailAsync(string campaignId, string sourceId, HttpStatusCode status, string code) =>
        await ShouldBeProblemAsync(await _api.Sources.Client.PostAsync(RunsUrl(campaignId, sourceId), null), status, code);

    private static async Task ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        using (response)
        {
            response.StatusCode.Should().Be(status);
            (await response.Content.ReadFromJsonAsync<JsonObject>())!["code"]!.GetValue<string>().Should().Be(code);
        }
    }

    private static string RunsUrl(string campaignId, string sourceId) => $"/api/campaigns/{campaignId}/state/sources/{sourceId}/runs";
}
