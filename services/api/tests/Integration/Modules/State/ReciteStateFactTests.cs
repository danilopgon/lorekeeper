using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Api.Common.Ai;
using Api.Modules.State.Application;
using Api.Modules.State.Domain;
using Api.SharedKernel;
using FluentAssertions;
using Integration.Common.Ai.Fakes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Integration.Modules.State.StateApi;

namespace Integration.Modules.State;

/// <summary>Re-citar: a fact looks for its fragment in the source's new version (US-08.7; `05`, `06`).</summary>
public sealed class ReciteStateFactTests : IAsyncLifetime
{
    private static readonly string LongNote = string.Join(
        "\n\n", Enumerable.Range(1, 12).Select(index => $"Parte {index}. " + string.Concat(Enumerable.Repeat("La marea sube. ", 110))));

    private StateApi _api = null!;
    private string _campaignId = null!;
    private string _sourceId = null!;
    private string _factId = null!;

    public async Task InitializeAsync()
    {
        _api = await StateApi.StartAsync(
            configureServices: services => services.Configure<StateProposalOptions>(options => options.ReciteTimeout = TimeSpan.FromSeconds(3)),
            useKestrel: true);
        _campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        _sourceId = await _api.PublishAsync(_campaignId, "Mirela murió.");
        await _api.ReconcileAsync();
        await _api.RunNextAsync();
        var proposalId = await _api.QueryAsync(db => db.Proposals.Select(proposal => proposal.Id).SingleAsync());
        using var response = await _api.Sources.Client.PostAsJsonAsync(
            $"/api/campaigns/{_campaignId}/state/proposals/{proposalId}/accept", new { entity = new { name = "Mirela Vos", kind = "npc" } });
        _factId = (await response.Content.ReadFromJsonAsync<JsonObject>())!["facts"]![0]!["id"]!.GetValue<string>();
    }

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task TheCitationMovesToTheFragmentThatStatesTheFact()
    {
        await _api.UpdateAsync(_campaignId, _sourceId, "Mirela Vos murió en el puerto.");
        _api.Reply = _ => Names(1);

        var (status, body) = await ReciteAsync();

        status.Should().Be(HttpStatusCode.OK);
        body["found"]!.GetValue<bool>().Should().BeTrue();
        var fact = body["fact"]!;
        fact["review"].Should().BeNull();
        fact["citation"]!["text"]!.GetValue<string>().Should().Be("Mirela Vos murió en el puerto.");
        fact["citation"]!["sourceState"]!.GetValue<string>().Should().Be("available");
        (fact["value"]!.GetValue<string>(), fact["edited"]!.GetValue<bool>()).Should().Be(("muerta", false));
        _api.Chat.Prompts[^1].Turns[0].Text.Should().StartWith("Hecho: Mirela Vos, estado: muerta\n");
        await ShouldFailAsync(HttpStatusCode.Conflict, "state_fact_not_updated");
    }

    [Fact]
    public async Task ALongVersionIsReadUntilAFragmentStatesIt()
    {
        await _api.UpdateAsync(_campaignId, _sourceId, LongNote);
        var before = _api.Chat.Prompts.Count;
        _api.Reply = _ => Names(_api.Chat.Prompts.Count - before == 2 ? 1 : 0);

        var (_, body) = await ReciteAsync();

        body["found"]!.GetValue<bool>().Should().BeTrue();
        body["fact"]!["citation"]!["startLine"]!.GetValue<int>().Should().BeGreaterThan(1);
        (_api.Chat.Prompts.Count - before).Should().Be(2, "the second batch answered");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    public async Task AFactNoFragmentStatesStaysFlagged(int number)
    {
        await _api.UpdateAsync(_campaignId, _sourceId, "Bren huyó.");
        _api.Reply = _ => Names(number);

        var (status, body) = await ReciteAsync();

        (status, body["found"]!.GetValue<bool>()).Should().Be((HttpStatusCode.OK, false));
        body["fact"]!["review"]!.GetValue<string>().Should().Be("source_updated");
        body["fact"]!["citation"]!["text"]!.GetValue<string>().Should().Be("Mirela murió.");
    }

    [Theory]
    [InlineData("ai_provider_unavailable")]
    [InlineData("ai_response_truncated")]
    [InlineData("ai_provider_invalid_response")]
    public async Task AProviderFailureChangesNothing(string code)
    {
        await _api.UpdateAsync(_campaignId, _sourceId, "Mirela murió ayer.");
        _api.Reply = _ => code switch
        {
            "ai_provider_unavailable" => AiErrors.Unavailable,
            "ai_response_truncated" => AiErrors.Truncated,
            _ => new ChatReply(FakeChatModel.ModelName, "El fragmento 1.")
        };

        await ShouldFailAsync(HttpStatusCode.ServiceUnavailable, code);

        (await FactAsync()).Fragment.Text.Should().Be("Mirela murió.");
    }

    [Fact]
    public async Task ReadingStopsWhenItTakesTooLong()
    {
        await _api.UpdateAsync(_campaignId, _sourceId, LongNote);
        _api.Reply = _ =>
        {
            Thread.Sleep(TimeSpan.FromSeconds(4));
            return Names(0);
        };

        await ShouldFailAsync(HttpStatusCode.ServiceUnavailable, "ai_provider_unavailable");
    }

    [Fact]
    public async Task AFactChangedWhileTheModelReadsKeepsItsCitation()
    {
        await _api.UpdateAsync(_campaignId, _sourceId, "Mirela murió ayer.");
        _api.Reply = _ =>
        {
            using var edited = _api.Sources.Client.PatchAsJsonAsync(
                $"/api/campaigns/{_campaignId}/state/facts/{_factId}", new { value = "viva" }).GetAwaiter().GetResult();
            edited.StatusCode.Should().Be(HttpStatusCode.OK);
            return Names(1);
        };

        (await ReciteAsync()).Body["found"]!.GetValue<bool>().Should().BeFalse();

        _api.Reply = _ =>
        {
            _api.UpdateAsync(_campaignId, _sourceId, "Mirela vive.").GetAwaiter().GetResult();
            return Names(1);
        };
        var (_, body) = await ReciteAsync();
        (body["found"]!.GetValue<bool>(), body["fact"]!["review"]!.GetValue<string>()).Should().Be((false, "source_updated"));
        (await FactAsync()).Fragment.Text.Should().Be("Mirela murió.");
    }

    [Fact]
    public async Task OnlyAnUpdatedSourceOfReadableSizeIsRead()
    {
        var before = _api.Chat.Prompts.Count;
        await ShouldFailAsync(HttpStatusCode.Conflict, "state_fact_not_updated");
        await _api.UpdateAsync(_campaignId, _sourceId, new string('a', 200 * 1024 + 1));
        await ShouldFailAsync(HttpStatusCode.Conflict, "state_source_too_large");
        await _api.RemoveAsync(_campaignId, _sourceId);
        await ShouldFailAsync(HttpStatusCode.Conflict, "state_fact_not_updated");

        _campaignId = await _api.CreateCampaignAsync("Marea de Sal");
        await ShouldFailAsync(HttpStatusCode.NotFound, "state_fact_not_found");
        _api.Chat.Prompts.Should().HaveCount(before);
    }

    private static Result<ChatReply> Names(int fragment) => new ChatReply(FakeChatModel.ModelName, $$"""{"fragmento":{{fragment}}}""");

    private Task<StateFact> FactAsync() => _api.QueryAsync(db => db.Facts.AsNoTracking().SingleAsync());

    private async Task<(HttpStatusCode Status, JsonObject Body)> ReciteAsync()
    {
        using var response = await _api.Sources.Client.PostAsync($"/api/campaigns/{_campaignId}/state/facts/{_factId}/recite", null);
        return (response.StatusCode, (await response.Content.ReadFromJsonAsync<JsonObject>())!);
    }

    private async Task ShouldFailAsync(HttpStatusCode status, string code)
    {
        var (actual, problem) = await ReciteAsync();
        (actual, problem["code"]?.GetValue<string>()).Should().Be((status, code));
    }
}
