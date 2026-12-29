using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Api.Modules.Sources.Application.Notion;
using Api.Modules.Sources.Domain;
using Api.Modules.Sources.Infrastructure.Notion;
using Api.Modules.Sources.Infrastructure.Persistence;
using FluentAssertions;
using Integration.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Integration.Modules.Sources.Notion;

/// <summary>The Notion routes (`06`, Notion) against PostgreSQL, with Notion replaced by a fake workspace.</summary>
public sealed class NotionEndpointTests : IAsyncLifetime
{
    private static readonly string Root = Id(1);
    private static readonly string OtherRoot = Id(50);

    private readonly FakeNotionReader _notion = new();
    private SourcesApi _api = null!;
    private string _campaignId = null!;

    public async Task InitializeAsync()
    {
        _api = await StartAsync(token: "test-token");
        _campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        _notion.Pages[Root] = new NotionPage(Root, "Campaña", false, []);
        _notion.Pages[OtherRoot] = new NotionPage(OtherRoot, "Otra campaña", false, []);
    }

    public async Task DisposeAsync() => await _api.DisposeAsync();

    private Task<SourcesApi> StartAsync(string token) => SourcesApi.StartAsync(
        runWorker: false,
        useKestrel: true,
        configureServices: services =>
        {
            services.Remove(services.Single(descriptor => descriptor.ImplementationType == typeof(NotionSyncWorker)));
            services.Replace(ServiceDescriptor.Scoped<INotionReader>(_ => _notion));
        },
        // Set explicitly, so that a token in the developer's user secrets never reaches these tests.
        settings: new Dictionary<string, string> { ["Notion:Token"] = token });

    private static string Id(int n) => $"00000000-0000-4000-8000-{n:D12}";

    private static string Link(string pageId) => $"https://www.notion.so/espacio/Campa%C3%B1a-{pageId.Replace("-", "", StringComparison.Ordinal)}?pvs=4";

    private static NotionBlock ChildPage(string id, string title) => new(id, "child_page", [], [], ChildTitle: title);

    private static NotionBlock Paragraph(string text) => new($"p-{text}", "paragraph", [new NotionText(text)], []);

    [Fact]
    public async Task ACampaignWithoutARootSaysOnlyWhetherATokenIsConfigured()
    {
        var notion = await GetAsync();

        notion.ToJsonString().Should().Be("""{"tokenConfigured":true,"root":null,"sourceCount":0,"lastRun":null,"excluded":[]}""");
    }

    [Fact]
    public async Task AnUnknownCampaignIsNotFoundOnEveryRoute()
    {
        var campaign = Guid.NewGuid();

        (await CodeAsync(await _api.Client.GetAsync($"/api/campaigns/{campaign}/notion"))).Should().Be((HttpStatusCode.NotFound, "campaign_not_found"));
        (await CodeAsync(await PutRootAsync(Link(Root), campaignId: campaign.ToString()))).Should().Be((HttpStatusCode.NotFound, "campaign_not_found"));
        (await CodeAsync(await _api.Client.PostAsync($"/api/campaigns/{campaign}/notion/syncs", null)))
            .Should().Be((HttpStatusCode.NotFound, "campaign_not_found"));
        (await CodeAsync(await _api.Client.DeleteAsync($"/api/campaigns/{campaign}/notion/exclusions/{Root}")))
            .Should().Be((HttpStatusCode.NotFound, "campaign_not_found"));
        (await CodeAsync(await _api.Client.GetAsync("/api/campaigns/nope/notion"))).Should().Be((HttpStatusCode.BadRequest, "campaign_id_invalid"));
    }

    [Fact]
    public async Task SettingTheRootReadsItFromNotionSavesItAndQueuesASync()
    {
        using var response = await PutRootAsync(Link(Root));

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var notion = (await response.Content.ReadFromJsonAsync<JsonObject>())!;
        var root = notion["root"]!;
        (root["pageId"]!.GetValue<string>(), root["title"]!.GetValue<string>(), root["url"]!.GetValue<string>()).Should().Be(
            (Root, "Campaña", "https://www.notion.so/00000000000040008000000000000001"));
        notion["lastRun"]!["state"]!.GetValue<string>().Should().Be("queued");
        notion["lastRun"]!["warnings"]!.AsArray().Should().BeEmpty();
        var run = await WithDbAsync(db => db.NotionSyncRuns.AsNoTracking().SingleAsync());
        run.RootPageId.Should().Be(Root);
        (await GetAsync())["lastRun"]!["id"]!.GetValue<string>().Should().Be(run.Id.ToString());
    }

    [Theory]
    [InlineData("https://www.notion.so/Ciudad-de-Varn")]
    [InlineData("")]
    [InlineData(null)]
    public async Task TextWithoutAPageIdIsRefusedBeforeNotionIsRead(string? page)
    {
        (await CodeAsync(await PutRootAsync(page))).Should().Be((HttpStatusCode.BadRequest, "notion_root_invalid"));
        (await WithDbAsync(db => db.NotionConnections.CountAsync())).Should().Be(0);
    }

    [Fact]
    public async Task AnOverlongPageIsRefusedAsTheRequestShape() =>
        (await CodeAsync(await PutRootAsync(new string('a', 2001)))).Should().Be((HttpStatusCode.BadRequest, "notion_root_invalid"));

    [Fact]
    public async Task NotionsAnswerAboutTheRootIsToldWithThePublicCodes()
    {
        string[] ids = [Id(10), Id(11), Id(12), Id(13), Id(14), Id(15), Id(16), Id(17)];
        _notion.Pages[ids[0]] = NotionErrors.NotAccessible;
        _notion.Pages[ids[1]] = NotionErrors.Rejected;
        _notion.Pages[ids[2]] = new NotionPage(ids[2], "En la papelera", InTrash: true, []);
        _notion.Pages[ids[3]] = NotionErrors.NotAPage;
        _notion.Pages[ids[4]] = NotionErrors.Unauthorized;
        _notion.Pages[ids[5]] = NotionErrors.Unavailable;
        _notion.Pages[ids[6]] = NotionErrors.Failed;
        _notion.Pages[ids[7]] = NotionErrors.NotConfigured;

        List<(HttpStatusCode, string)> answers = [];
        foreach (var id in ids)
        {
            answers.Add(await CodeAsync(await PutRootAsync(id)));
        }

        answers.Should().Equal(
            (HttpStatusCode.Conflict, "notion_root_not_accessible"),
            (HttpStatusCode.Conflict, "notion_root_not_accessible"),
            (HttpStatusCode.Conflict, "notion_root_not_accessible"),
            (HttpStatusCode.Conflict, "notion_root_not_page"),
            (HttpStatusCode.ServiceUnavailable, "notion_unauthorized"),
            (HttpStatusCode.ServiceUnavailable, "notion_unavailable"),
            (HttpStatusCode.ServiceUnavailable, "notion_sync_failed"),
            (HttpStatusCode.ServiceUnavailable, "notion_sync_failed"));
        (await WithDbAsync(db => db.NotionConnections.CountAsync())).Should().Be(0, "a root Notion refuses is not saved");
        (await WithDbAsync(db => db.NotionSyncRuns.CountAsync())).Should().Be(0);
    }

    [Fact]
    public async Task ARootCannotChangeWhileItsCampaignSyncs()
    {
        (await PutRootAsync(Root)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        (await CodeAsync(await PutRootAsync(OtherRoot))).Should().Be((HttpStatusCode.Conflict, "notion_sync_in_progress"));
        (await CodeAsync(await PutRootAsync(Root))).Should().Be((HttpStatusCode.Conflict, "notion_sync_in_progress"));
        (await CodeAsync(await PostSyncAsync())).Should().Be((HttpStatusCode.Conflict, "notion_sync_in_progress"));
        (await WithDbAsync(db => db.NotionConnections.SingleAsync())).RootPageId.Should().Be(Root);
    }

    [Fact]
    public async Task ChangingTheRootOfACampaignWithNotionSourcesNeedsConfirmationAndItsSyncRemovesThem()
    {
        var city = Id(2);
        _notion.Blocks[Root] = [ChildPage(city, "Ciudad de Varn")];
        _notion.Blocks[city] = [Paragraph("El puerto")];
        await ConfigureAndSyncAsync(Root);
        (await GetAsync())["sourceCount"]!.GetValue<int>().Should().Be(1);

        (await CodeAsync(await PutRootAsync(OtherRoot))).Should().Be((HttpStatusCode.Conflict, "notion_root_change_unconfirmed"));
        (await CodeAsync(await PutRootAsync(OtherRoot, confirm: false))).Should().Be((HttpStatusCode.Conflict, "notion_root_change_unconfirmed"));
        using (var sameRoot = await PutRootAsync(Root))
        {
            sameRoot.StatusCode.Should().Be(HttpStatusCode.Accepted, "saving the same root again only queues a sync");
        }

        (await SyncNextAsync()).Should().BeTrue();
        using var changed = await PutRootAsync(OtherRoot, confirm: true);

        changed.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var notion = (await changed.Content.ReadFromJsonAsync<JsonObject>())!;
        notion["root"]!["title"]!.GetValue<string>().Should().Be("Otra campaña");
        notion["sourceCount"]!.GetValue<int>().Should().Be(1, "the sources stay until the sync that the change starts");
        (await SyncNextAsync()).Should().BeTrue();
        (await GetAsync())["sourceCount"]!.GetValue<int>().Should().Be(0);
        (await WithDbAsync(db => db.NotionSyncRuns.AsNoTracking().SingleAsync())).Removed.Should().Be(1);
    }

    [Fact]
    public async Task ARequestThatReadNotionWhileAnotherChangedTheRootQueuesNothing()
    {
        await ConfigureAndSyncAsync(Root);
        var replaced = false;
        _notion.BeforePage = async _ =>
        {
            if (replaced)
            {
                return;
            }

            replaced = true;
            // Another request changes the root and its sync finishes while this one waits on Notion.
            (await PutRootAsync(OtherRoot, confirm: true)).StatusCode.Should().Be(HttpStatusCode.Accepted);
            (await SyncNextAsync()).Should().BeTrue();
        };

        (await CodeAsync(await PutRootAsync(Root))).Should().Be((HttpStatusCode.Conflict, "notion_sync_in_progress"));

        (await WithDbAsync(db => db.NotionConnections.AsNoTracking().SingleAsync())).RootPageId.Should().Be(OtherRoot);
        (await WithDbAsync(db => db.NotionSyncRuns.AsNoTracking().SingleAsync())).Should().BeEquivalentTo(
            new { RootPageId = OtherRoot, State = NotionSyncRunState.Succeeded }, "the stale request queued no run of the old root");
    }

    [Fact]
    public async Task TheSourceStreamFollowsARunFromQueuedToSucceededWithItsSources()
    {
        var city = Id(2);
        _notion.Blocks[Root] = [ChildPage(city, "Ciudad de Varn")];
        _notion.Blocks[city] = [Paragraph("El puerto")];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var events = await SseStream.OpenAsync(_api.Client, $"/api/campaigns/{_campaignId}/sources/events", timeout.Token);

        (await PutRootAsync(Root)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        var queued = await events.ReadUntilAsync(message => message.Name == "notion-sync-changed", timeout.Token);
        queued.Data["state"]!.GetValue<string>().Should().Be("queued");
        (await SyncNextAsync()).Should().BeTrue();
        var succeeded = await events.ReadUntilAsync(
            message => message.Name == "notion-sync-changed" && message.Data["state"]!.GetValue<string>() == "succeeded",
            timeout.Token);
        succeeded.Data["id"]!.GetValue<string>().Should().Be(queued.Data["id"]!.GetValue<string>());
        succeeded.Data["created"]!.GetValue<int>().Should().Be(1);
        // The two subscriptions are forwarded independently, so the source event may come after the run's.
        static bool NotionSource(SseMessage message) => message.Name == "source-changed" && message.Data["origin"]!.GetValue<string>() == "notion";
        if (!events.Received.Any(NotionSource))
        {
            await events.ReadUntilAsync(NotionSource, timeout.Token);
        }
    }

    [Fact]
    public async Task ASyncNeedsARootAndKeepsOnlyTheLatestRun()
    {
        (await CodeAsync(await PostSyncAsync())).Should().Be((HttpStatusCode.Conflict, "notion_root_not_configured"));
        await ConfigureAndSyncAsync(Root);
        var first = await WithDbAsync(db => db.NotionSyncRuns.AsNoTracking().SingleAsync());

        using var response = await PostSyncAsync();

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var run = (await response.Content.ReadFromJsonAsync<JsonObject>())!;
        run["state"]!.GetValue<string>().Should().Be("queued");
        run["attempts"]!.GetValue<int>().Should().Be(0);
        var kept = await WithDbAsync(db => db.NotionSyncRuns.AsNoTracking().SingleAsync());
        kept.Id.Should().NotBe(first.Id);
        run["id"]!.GetValue<string>().Should().Be(kept.Id.ToString());
    }

    [Fact]
    public async Task AnExcludedPageIsListedUntilItIsIncludedAndTheNextSyncImportsItAsANewSource()
    {
        var harbour = Id(2);
        var lighthouse = Id(3);
        _notion.Blocks[Root] = [ChildPage(lighthouse, "Faro"), ChildPage(harbour, "Puerto")];
        _notion.Blocks[harbour] = [Paragraph("Barcos")];
        _notion.Blocks[lighthouse] = [Paragraph("Luz")];
        await ConfigureAndSyncAsync(Root);
        var sources = await _api.ListAsync(_campaignId);
        foreach (var source in sources)
        {
            (await _api.Client.DeleteAsync($"/api/campaigns/{_campaignId}/sources/{source!["id"]}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        var notion = await GetAsync();
        notion["excluded"]!.ToJsonString().Should().Be(
            $$"""[{"notionPageId":"{{lighthouse}}","title":"Faro"},{"notionPageId":"{{harbour}}","title":"Puerto"}]""");
        notion["sourceCount"]!.GetValue<int>().Should().Be(0);

        using var included = await _api.Client.DeleteAsync($"/api/campaigns/{_campaignId}/notion/exclusions/{harbour.Replace("-", "", StringComparison.Ordinal)}");

        included.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await GetAsync())["excluded"]!.AsArray().Select(page => page!["notionPageId"]!.GetValue<string>()).Should().Equal(lighthouse);
        (await CodeAsync(await PostSyncAsync())).Item1.Should().Be(HttpStatusCode.Accepted);
        (await SyncNextAsync()).Should().BeTrue();
        var run = await WithDbAsync(db => db.NotionSyncRuns.AsNoTracking().SingleAsync());
        run.Should().BeEquivalentTo(new { Created = 1, Excluded = 1 });
        (await _api.ListAsync(_campaignId)).Select(source => source!["title"]!.GetValue<string>()).Should().Equal("Puerto");
    }

    [Fact]
    public async Task OnlyAnExcludedPageOfTheCampaignCanBeIncluded()
    {
        var harbour = Id(2);
        _notion.Blocks[Root] = [ChildPage(harbour, "Puerto")];
        _notion.Blocks[harbour] = [Paragraph("Barcos")];
        await ConfigureAndSyncAsync(Root);

        (await CodeAsync(await _api.Client.DeleteAsync($"/api/campaigns/{_campaignId}/notion/exclusions/puerto")))
            .Should().Be((HttpStatusCode.BadRequest, "notion_page_id_invalid"));
        (await CodeAsync(await _api.Client.DeleteAsync($"/api/campaigns/{_campaignId}/notion/exclusions/{harbour}")))
            .Should().Be((HttpStatusCode.NotFound, "notion_exclusion_not_found"), "the page is linked but not excluded");
        (await CodeAsync(await _api.Client.DeleteAsync($"/api/campaigns/{_campaignId}/notion/exclusions/{Id(99)}")))
            .Should().Be((HttpStatusCode.NotFound, "notion_exclusion_not_found"));
        (await WithDbAsync(db => db.NotionPages.CountAsync())).Should().Be(1);
    }

    [Fact]
    public async Task WithoutATokenNotionCanBeReadButNotConfiguredOrSynced()
    {
        await using var api = await StartAsync(token: "");
        var campaignId = await api.CreateCampaignAsync("Sin token");

        (await api.Client.GetFromJsonAsync<JsonObject>($"/api/campaigns/{campaignId}/notion"))!["tokenConfigured"]!.GetValue<bool>().Should().BeFalse();
        (await CodeAsync(await api.Client.PutAsJsonAsync($"/api/campaigns/{campaignId}/notion/root", new { page = "no es un enlace" })))
            .Should().Be((HttpStatusCode.ServiceUnavailable, "notion_not_configured"), "the token is checked before the page");
        (await CodeAsync(await api.Client.PostAsync($"/api/campaigns/{campaignId}/notion/syncs", null)))
            .Should().Be((HttpStatusCode.ServiceUnavailable, "notion_not_configured"));
    }

    private async Task ConfigureAndSyncAsync(string root)
    {
        (await PutRootAsync(root)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await SyncNextAsync()).Should().BeTrue();
    }

    private Task<bool> SyncNextAsync() => _api.Services.GetRequiredService<NotionSyncRunner>().RunNextAsync(CancellationToken.None);

    private Task<HttpResponseMessage> PutRootAsync(string? page, bool? confirm = null, string? campaignId = null) =>
        _api.Client.PutAsJsonAsync($"/api/campaigns/{campaignId ?? _campaignId}/notion/root", new { page, confirm });

    private Task<HttpResponseMessage> PostSyncAsync() => _api.Client.PostAsync($"/api/campaigns/{_campaignId}/notion/syncs", null);

    private async Task<JsonObject> GetAsync() =>
        (await _api.Client.GetFromJsonAsync<JsonObject>($"/api/campaigns/{_campaignId}/notion"))!;

    private static async Task<(HttpStatusCode, string)> CodeAsync(HttpResponseMessage response)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            var code = body.Length == 0 ? "" : JsonNode.Parse(body)?["code"]?.GetValue<string>() ?? "";
            return (response.StatusCode, code);
        }
    }

    private async Task<T> WithDbAsync<T>(Func<SourcesDbContext, Task<T>> action)
    {
        await using var scope = _api.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<SourcesDbContext>());
    }
}
