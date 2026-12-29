using System.Net.Http.Json;
using Api.Modules.Sources.Application.Notion;
using Api.Modules.Sources.Application.SyncNotion;
using Api.Modules.Sources.Domain;
using Api.Modules.Sources.Infrastructure.Ingestion;
using Api.Modules.Sources.Infrastructure.Notion;
using Api.Modules.Sources.Infrastructure.Persistence;
using Api.SharedKernel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Integration.Modules.Sources.Notion;

/// <summary>How a sync run reads and stages a root, against PostgreSQL (`03`, NotionSyncRun; ADR-009 amended for 04B).</summary>
public sealed class NotionSyncRunTests : IAsyncLifetime
{
    private static readonly string Root = Id(1);

    private readonly FakeNotionReader _notion = new();
    private readonly BeforeStagedPage _beforeStagedPage = new();
    private SourcesApi _api = null!;
    private Guid _campaignId;

    public async Task InitializeAsync()
    {
        _api = await SourcesApi.StartAsync(runWorker: false, configureServices: services =>
        {
            services.Remove(services.Single(descriptor => descriptor.ImplementationType == typeof(NotionSyncWorker)));
            services.Replace(ServiceDescriptor.Scoped<INotionReader>(_ => _notion));
            services.Replace(ServiceDescriptor.Scoped<INotionSyncRepository>(provider =>
                new HookedSyncRepository(new NotionSyncRepository(provider.GetRequiredService<SourcesDbContext>()), _beforeStagedPage)));
        });
        _api.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<NotionSyncOptions>>().Value.Sync.RetryBaseDelay = TimeSpan.Zero;
        _campaignId = Guid.Parse(await _api.CreateCampaignAsync("Corona de Ceniza"));
        _notion.Pages[Root] = new NotionPage(Root, "Campaña", false, []);
        await WithDbAsync(db =>
        {
            db.NotionConnections.Add(NotionConnection.Create(_campaignId, Root, "Título viejo", DateTimeOffset.UtcNow));
            return db.SaveChangesAsync();
        });
    }

    public async Task DisposeAsync() => await _api.DisposeAsync();

    private static string Id(int n) => $"00000000-0000-4000-8000-{n:D12}";

    private static NotionBlock ChildPage(string id, string title) => new(id, "child_page", [], [], ChildTitle: title);

    private static NotionBlock Paragraph(string text) => new($"p-{text}", "paragraph", [new NotionText(text)], []);

    [Fact]
    public async Task ARunStagesEveryPageWhileReadingAndSucceedsWithTheCounts()
    {
        var city = Id(2);
        var tavern = Id(3);
        _notion.Blocks[Root] = [ChildPage(city, "Ciudad de Varn")];
        _notion.Blocks[city] = [Paragraph("El puerto"), ChildPage(tavern, "Taberna")];
        _notion.Blocks[tavern] = [Paragraph("Cerveza"), new NotionBlock("v", "video", [], [])];
        var stagedWhileReading = new List<NotionStagedPage>();
        _notion.BeforeBlocks = async pageId =>
        {
            if (pageId == tavern)
            {
                stagedWhileReading.AddRange(await WithDbAsync(db => db.NotionStagedPages.AsNoTracking().ToListAsync()));
            }
        };
        await QueueAsync();

        (await RunNextAsync()).Should().BeTrue();

        var staged = stagedWhileReading.Should().ContainSingle("the city was staged before the tavern was read").Subject;
        staged.Should().BeEquivalentTo(new { NotionPageId = city, ContainerId = Root, NotionTitle = "Ciudad de Varn", Ordinal = 1, Body = "El puerto" });
        var run = await RunAsync();
        run.Should().BeEquivalentTo(new
        {
            State = NotionSyncRunState.Succeeded,
            Attempts = 1,
            PagesFound = 2,
            PagesRead = 2,
            Incomplete = false,
            ErrorCode = (string?)null,
            ClaimId = (Guid?)null
        });
        run.StartedAt.Should().NotBeNull();
        run.FinishedAt.Should().NotBeNull();
        (await WithDbAsync(db => db.NotionStagedPages.CountAsync())).Should().Be(0, "a finished run keeps nothing staged");
        (await WithDbAsync(db => db.NotionConnections.SingleAsync())).RootTitle.Should().Be("Campaña");
        (await _api.ListAsync(_campaignId.ToString())).Should().HaveCount(2);
    }

    [Fact]
    public async Task AStagedRowKeepsItsPropertiesUnsupportedBlocksAndWarningsForTheEnd()
    {
        var database = Id(2);
        var row = Id(3);
        var next = Id(4);
        IReadOnlyList<NotionProperty> properties =
        [
            new NotionProperty("Estado", new NotionChoiceValue("Ocurrido")),
            new NotionProperty("Lugares", new NotionRelationValue([Id(9)])),
            new NotionProperty("Texto", new NotionTextValue([new NotionText("Varn", Bold: true)])),
            new NotionProperty("Etiquetas", new NotionChoicesValue(["puerto", "faro"])),
            new NotionProperty("Sesión", new NotionNumberValue(3.5m)),
            new NotionProperty("Fecha", new NotionDateValue("2026-10-12", "2026-10-13")),
            new NotionProperty("Hecho", new NotionCheckboxValue(true)),
            new NotionProperty("Web", new NotionPlainValue("https://example.com")),
            new NotionProperty("Doble", new NotionIgnoredValue("formula"))
        ];
        _notion.Blocks[Root] = [new NotionBlock(database, "child_database", [], [], ChildTitle: "Sesiones")];
        _notion.DataSources[database] = ["ds"];
        _notion.Rows["ds"] = [new NotionPage(row, "Sesión 3", false, properties), new NotionPage(next, "Sesión 4", false, [])];
        _notion.Blocks[row] = [new NotionBlock("v", "video", [], []), new NotionBlock("s", "synced_block", [], [], Unreadable: true)];
        NotionStagedPage? staged = null;
        _notion.BeforeBlocks = async pageId =>
        {
            if (pageId == next)
            {
                staged = await WithDbAsync(db => db.NotionStagedPages.AsNoTracking().SingleAsync());
            }
        };
        await QueueAsync();

        await RunNextAsync();

        staged.Should().NotBeNull();
        staged!.ContainerId.Should().Be(database);
        NotionPageRenderer.Compose(NotionStaging.Properties(staged), "", _ => "El faro")
            .Should().Be(NotionPageRenderer.Compose(properties, "", _ => "El faro"))
            .And.Contain("Lugares: El faro").And.Contain("Texto: **Varn**").And.Contain("Fecha: 2026-10-12 → 2026-10-13");
        NotionStaging.Unsupported(staged).Should().Equal(new Dictionary<string, int> { ["video"] = 1 });
        NotionStaging.Warnings(staged).Should().Equal(NotionWarningKinds.SyncedBlockUnreadable);
        (await RunAsync()).State.Should().Be(NotionSyncRunState.Succeeded);
    }

    [Fact]
    public async Task NotionUnavailableAtTheRootIsRetriedAndThenFails()
    {
        _notion.Pages[Root] = NotionErrors.Unavailable;
        await QueueAsync();

        await RunNextAsync();
        (await RunAsync()).Should().BeEquivalentTo(new { State = NotionSyncRunState.Queued, Attempts = 1, ErrorCode = (string?)null });

        await RunNextAsync();
        await RunNextAsync();

        (await RunAsync()).Should().BeEquivalentTo(new { State = NotionSyncRunState.Failed, Attempts = 3, ErrorCode = "notion_unavailable" });
        (await RunNextAsync()).Should().BeFalse();
    }

    [Theory]
    [InlineData("too_large", "notion_root_too_large")]
    [InlineData("not_accessible", "notion_root_not_accessible")]
    [InlineData("unauthorized", "notion_unauthorized")]
    [InlineData("not_a_page", "notion_sync_failed")]
    public async Task ARootThatCannotBeReadFailsAtOnceAndStagesNothing(string failure, string code)
    {
        _notion.Blocks[Root] = [ChildPage(Id(2), "A"), ChildPage(Id(3), "B")];
        switch (failure)
        {
            case "too_large":
                _api.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<NotionSyncOptions>>().Value.MaxPages = 1;
                break;
            case "not_accessible":
                _notion.Pages[Root] = NotionErrors.NotAccessible;
                break;
            case "unauthorized":
                _notion.Pages[Root] = NotionErrors.Unauthorized;
                break;
            default:
                _notion.Pages[Root] = NotionErrors.NotAPage;
                break;
        }

        await QueueAsync();

        await RunNextAsync();

        (await RunAsync()).Should().BeEquivalentTo(new { State = NotionSyncRunState.Failed, Attempts = 1, ErrorCode = code });
        (await WithDbAsync(db => db.NotionStagedPages.CountAsync())).Should().Be(0);
    }

    [Fact]
    public async Task AWorkerWhoseClaimWasTakenOverStopsWithoutWriting()
    {
        var first = Id(2);
        var second = Id(3);
        _notion.Blocks[Root] = [ChildPage(first, "A"), ChildPage(second, "B")];
        _notion.BeforeBlocks = pageId => pageId == second
            ? WithDbAsync(db => db.Database.ExecuteSqlRawAsync("UPDATE notion_sync_runs SET claim_id = gen_random_uuid()"))
            : Task.CompletedTask;
        await QueueAsync();

        await RunNextAsync();

        var run = await RunAsync();
        run.State.Should().Be(NotionSyncRunState.Reading, "the worker that holds the run now finishes it");
        run.PagesRead.Should().Be(1, "the stale worker did not record the second page");
        (await WithDbAsync(db => db.NotionStagedPages.Select(page => page.NotionPageId).ToListAsync())).Should().Equal(first);
    }

    [Fact]
    public async Task ARunThatCrashedOnItsLastAttemptFailsInsteadOfRunningAgain()
    {
        await QueueAsync();
        await WithDbAsync(db => db.Database.ExecuteSqlRawAsync(
            "UPDATE notion_sync_runs SET state = 'applying', attempts = 3, lease_expires_at = now() - interval '1 minute', claim_id = gen_random_uuid()"));

        (await RunNextAsync()).Should().BeFalse();

        (await RunAsync()).Should().BeEquivalentTo(new { State = NotionSyncRunState.Failed, ErrorCode = "notion_sync_failed" });
    }

    [Fact]
    public async Task ACampaignHasAtMostOneRunInProgress()
    {
        await QueueAsync();

        var second = () => QueueAsync();

        (await second.Should().ThrowAsync<DbUpdateException>()).WithInnerException<PostgresException>()
            .Which.ConstraintName.Should().Be("ix_notion_sync_runs_active_campaign");
    }

    [Fact]
    public async Task AFirstSyncCreatesNotionSourcesWhoseFirstVersionNeverProposesOnItsOwn()
    {
        var city = Id(2);
        var database = Id(3);
        var row = Id(4);
        var emptyRow = Id(5);
        var linkedView = Id(8);
        _notion.Blocks[Root] =
        [
            ChildPage(city, "Ciudad de Varn"),
            new NotionBlock(database, "child_database", [], [], ChildTitle: "Sesiones"),
            new NotionBlock(linkedView, "child_database", [], [], ChildTitle: "Vista")
        ];
        _notion.Blocks[city] = [new NotionBlock("h", "heading_1", [new NotionText("Puerto")], []), Paragraph("Barcos")];
        _notion.DataSources[database] = ["ds"];
        _notion.Rows["ds"] =
        [
            new NotionPage(row, "Sesión 3", false, [
                new NotionProperty("Estado", new NotionChoiceValue("Ocurrido")),
                new NotionProperty("Sesión", new NotionNumberValue(3))
            ]),
            new NotionPage(emptyRow, "Vacía", false, [])
        ];
        _notion.Blocks[row] = [Paragraph("Llegada"), new NotionBlock("v", "video", [], [])];

        var run = await SyncAsync();

        run.Should().BeEquivalentTo(new { State = NotionSyncRunState.Succeeded, Created = 2, Empty = 1, Updated = 0, Unchanged = 0 });
        (await WarningsAsync(run)).Should().BeEquivalentTo(new[]
        {
            (Root, NotionWarningKinds.DatabaseUnreadable, (string?)null),
            (row, NotionWarningKinds.UnsupportedBlocks, (string?)"""{"video":1}""")
        });
        var sources = await WithDbAsync(db => db.Sources.AsNoTracking().ToListAsync());
        sources.Should().OnlyContain(source => source.Origin == SourceOrigin.Notion);
        var session = sources.Single(source => source.Title.Value == "Sesión 3");
        session.KnowledgeStatus.Should().Be(KnowledgeStatus.Occurred);
        session.SessionNumber.Should().Be(3);
        (await LinksAsync()).Select(link => (link.NotionPageId, link.ContainerId, link.ParentPageId, link.NotionTitle))
            .Should().BeEquivalentTo(new[]
            {
                (city, Root, Root, "Ciudad de Varn"), (row, database, Root, "Sesión 3"), (emptyRow, database, Root, "Vacía")
            });
        (await ProposesAutomaticallyAsync()).Should().Equal(false, false);

        await PublishAsync();

        var citySource = sources.Single(source => source.Title.Value == "Ciudad de Varn").Id;
        (await WithDbAsync(db => db.Chunks.AsNoTracking()
                .Where(chunk => db.Versions.Any(version => version.Id == chunk.SourceVersionId && version.SourceId == citySource))
                .Select(chunk => chunk.HeadingPath)
                .ToListAsync()))
            .Should().ContainSingle().Which.Should().Equal("Puerto");
    }

    [Fact]
    public async Task ALaterSyncQueuesOnlyWhatChangedAndKeepsTheFieldsTheOperatorEdited()
    {
        var city = Id(2);
        var tavern = Id(3);
        _notion.Blocks[Root] = [ChildPage(city, "Ciudad de Varn"), ChildPage(tavern, "Taberna")];
        _notion.Blocks[city] = [Paragraph("El puerto")];
        _notion.Blocks[tavern] = [Paragraph("Cerveza")];
        await SyncAsync();
        await PublishAsync();
        await WithDbAsync(db => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE notion_pages SET title_edited = TRUE WHERE notion_page_id = {tavern}"));
        await WithDbAsync(db => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE sources SET title = 'Mi taberna' WHERE id = (SELECT source_id FROM notion_pages WHERE notion_page_id = {tavern})"));
        _notion.Blocks[Root] = [ChildPage(city, "Ciudad de Varn"), ChildPage(tavern, "Taberna del Faro")];
        _notion.Blocks[city] = [Paragraph("El puerto nuevo")];

        var run = await SyncAsync();

        run.Should().BeEquivalentTo(new { Created = 0, Updated = 1, Unchanged = 1 });
        (await WarningsAsync(run)).Should().BeEmpty();
        (await WithDbAsync(db => db.Sources.AsNoTracking().ToListAsync())).Select(source => source.Title.Value)
            .Should().BeEquivalentTo("Ciudad de Varn", "Mi taberna");
        (await LinksAsync()).Single(link => link.NotionPageId == tavern).NotionTitle.Should().Be("Taberna del Faro");
        (await ProposesAutomaticallyAsync()).Should().Equal(
            [false, false, true],
            "only the city got a new version, and its source had already published one");
    }

    [Fact]
    public async Task AGonePageIsRemovedOnlyByACompleteRunAndAnExcludedPageIsSkipped()
    {
        var kept = Id(2);
        var gone = Id(3);
        var excluded = Id(4);
        _notion.Blocks[Root] = [ChildPage(kept, "A"), ChildPage(gone, "B"), ChildPage(excluded, "C")];
        foreach (var page in new[] { kept, gone, excluded })
        {
            _notion.Blocks[page] = [Paragraph(page)];
        }

        await SyncAsync();
        await WithDbAsync(db => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE notion_pages SET excluded_at = now() WHERE notion_page_id = {excluded}"));
        _notion.Blocks[Root] = [ChildPage(kept, "A"), ChildPage(excluded, "C")];
        _notion.BlockErrors[kept] = NotionErrors.Unavailable;

        var incomplete = await SyncAsync();

        incomplete.Should().BeEquivalentTo(new { Incomplete = true, Removed = 0, Excluded = 1, Unchanged = 1 });
        (await LinksAsync()).Should().HaveCount(3, "an incomplete run removes nothing");

        _notion.BlockErrors.Clear();
        var complete = await SyncAsync();

        complete.Should().BeEquivalentTo(new { Incomplete = false, Removed = 1, Excluded = 1, Unchanged = 1 });
        (await LinksAsync()).Select(link => link.NotionPageId).Should().BeEquivalentTo(kept, excluded);
        var removed = await WithDbAsync(db => db.Sources.AsNoTracking().Where(source => source.RemovedAt != null).ToListAsync());
        removed.Should().ContainSingle().Which.Title.Value.Should().Be("B");
        (await WithDbAsync(db => db.Versions.CountAsync(version => version.SourceId == removed[0].Id))).Should().Be(0);
    }

    [Fact]
    public async Task PagesUnderAPageThatCannotBeListedKeepTheirSourcesDownTheWholeChain()
    {
        var page = Id(2);
        var child = Id(3);
        var database = Id(4);
        var row = Id(5);
        _notion.Blocks[Root] = [ChildPage(page, "P")];
        _notion.Blocks[page] = [Paragraph("p"), ChildPage(child, "C")];
        _notion.Blocks[child] = [Paragraph("c"), new NotionBlock(database, "child_database", [], [], ChildTitle: "D")];
        _notion.DataSources[database] = ["ds"];
        _notion.Rows["ds"] = [new NotionPage(row, "R", false, [])];
        _notion.Blocks[row] = [Paragraph("r")];
        (await SyncAsync()).Created.Should().Be(3);
        _notion.BlockErrors[page] = NotionErrors.NotAccessible;

        var run = await SyncAsync();

        run.Should().BeEquivalentTo(new { State = NotionSyncRunState.Succeeded, Incomplete = false, Removed = 0, Unchanged = 1 });
        (await WarningsAsync(run)).Select(warning => (warning.PageId, warning.Kind)).Should().BeEquivalentTo(new[]
        {
            (page, NotionWarningKinds.Unreadable),
            (child, NotionWarningKinds.Unreadable),
            (row, NotionWarningKinds.Unreadable)
        });
        (await LinksAsync()).Should().HaveCount(3);
        (await WithDbAsync(db => db.Sources.CountAsync(source => source.RemovedAt == null))).Should().Be(3);
    }

    [Fact]
    public async Task AnEmptyPageKeepsTheChainToThePagesUnderItAndBecomesASourceOnceItHasText()
    {
        var page = Id(2);
        var empty = Id(3);
        var child = Id(4);
        _notion.Blocks[Root] = [ChildPage(page, "A")];
        _notion.Blocks[page] = [Paragraph("a"), ChildPage(empty, "B")];
        _notion.Blocks[empty] = [ChildPage(child, "C")];
        _notion.Blocks[child] = [Paragraph("c")];
        (await SyncAsync()).Should().BeEquivalentTo(new { Created = 2, Empty = 1 });
        (await LinksAsync()).Single(link => link.NotionPageId == empty).SourceId.Should().BeNull();
        _notion.BlockErrors[page] = NotionErrors.NotAccessible;

        var unreadable = await SyncAsync();

        unreadable.Should().BeEquivalentTo(new { Removed = 0, Unchanged = 1 });
        (await WarningsAsync(unreadable)).Select(warning => (warning.PageId, warning.Kind)).Should().BeEquivalentTo(new[]
        {
            (page, NotionWarningKinds.Unreadable),
            (child, NotionWarningKinds.Unreadable)
        });
        (await WithDbAsync(db => db.Sources.CountAsync(source => source.RemovedAt == null))).Should().Be(2);

        _notion.BlockErrors.Clear();
        _notion.Blocks[empty] = [Paragraph("b"), ChildPage(child, "C")];
        var withText = await SyncAsync();

        withText.Should().BeEquivalentTo(new { Created = 1, Unchanged = 2, Empty = 0 });
        var link = (await LinksAsync()).Single(link => link.NotionPageId == empty);
        link.SourceId.Should().NotBeNull();
        (await WithDbAsync(db => db.Sources.AsNoTracking().SingleAsync(source => source.Id == link.SourceId))).Title.Value.Should().Be("B");
    }

    [Fact]
    public async Task APageThatCannotBeWrittenKeepsItsPreviousVersionWithAWarning()
    {
        var changed = Id(2);
        var emptied = Id(3);
        var huge = Id(4);
        var hugeNew = Id(5);
        _notion.Blocks[Root] = [ChildPage(changed, "X"), ChildPage(emptied, "Y"), ChildPage(huge, "Z")];
        _notion.Blocks[changed] = [Paragraph("x1")];
        _notion.Blocks[emptied] = [Paragraph("y")];
        _notion.Blocks[huge] = [Paragraph("z")];
        await SyncAsync();
        await PublishAsync();
        var tooLarge = new NotionBlock("big", "paragraph", [new NotionText(new string('a', SourceText.MaxBytes + 1))], []);
        _notion.Blocks[Root] = [ChildPage(changed, "X"), ChildPage(emptied, "Y"), ChildPage(huge, "Z"), ChildPage(hugeNew, "W")];
        _notion.Blocks[changed] = [Paragraph("x2")];
        _notion.Blocks[emptied] = [];
        _notion.Blocks[huge] = [tooLarge];
        _notion.Blocks[hugeNew] = [tooLarge];

        var run = await SyncAsync();

        run.Should().BeEquivalentTo(new { Created = 0, Updated = 1, Empty = 1, Unchanged = 1 });
        (await WarningsAsync(run)).Select(warning => (warning.PageId, warning.Kind)).Should().BeEquivalentTo(new[]
        {
            (emptied, NotionWarningKinds.BecameEmpty),
            (huge, NotionWarningKinds.TooLarge),
            (hugeNew, NotionWarningKinds.TooLarge)
        });
        (await WithDbAsync(db => db.Sources.CountAsync())).Should().Be(3, "a new page over 1 MiB is not written");

        _notion.Blocks[changed] = [Paragraph("x3")];
        var processing = await SyncAsync();

        (await WarningsAsync(processing)).Should().Contain(warning => warning.PageId == changed && warning.Kind == NotionWarningKinds.SourceProcessing);

        _notion.Blocks[changed] = [Paragraph("x2")];
        var queuedAlready = await SyncAsync();

        (await WarningsAsync(queuedAlready)).Should().NotContain(warning => warning.PageId == changed, "the waiting version already has that text");

        _notion.Blocks[changed] = [Paragraph("x1")];
        var reverted = await SyncAsync();

        (await WarningsAsync(reverted)).Should().Contain(
            warning => warning.PageId == changed && warning.Kind == NotionWarningKinds.SourceProcessing,
            "the waiting version would publish over the text Notion has again");
    }

    [Fact]
    public async Task ARetriedAttemptFindsTheSourcesItAlreadyCreatedAndCountsAgainFromZero()
    {
        _notion.Blocks[Root] = [ChildPage(Id(2), "A"), ChildPage(Id(3), "B")];
        _notion.Blocks[Id(2)] = [Paragraph("a")];
        _notion.Blocks[Id(3)] = [Paragraph("b")];
        (await SyncAsync()).Created.Should().Be(2);
        await WithDbAsync(db => db.Database.ExecuteSqlRawAsync(
            "UPDATE notion_sync_runs SET state = 'applying', lease_expires_at = now() - interval '1 minute', claim_id = gen_random_uuid()"));

        (await RunNextAsync()).Should().BeTrue();

        var run = await RunAsync();
        run.Should().BeEquivalentTo(new { State = NotionSyncRunState.Succeeded, Attempts = 2, Created = 0, Unchanged = 2 });
        (await WarningsAsync(run)).Should().BeEmpty();
        (await WithDbAsync(db => db.Sources.CountAsync())).Should().Be(2);
    }

    [Fact]
    public async Task TheOperatorsEditsOfANotionSourceStopTheSyncFromWritingThoseFields()
    {
        var page = Id(2);
        _notion.Blocks[Root] = [ChildPage(page, "Ciudad de Varn")];
        _notion.Blocks[page] = [Paragraph("El puerto")];
        await SyncAsync();
        var sourceId = await SourceIdAsync(page);
        (await _api.ListAsync(_campaignId.ToString())).Single()!["origin"]!.GetValue<string>().Should().Be("notion");

        await PatchAsync(sourceId, new { title = "Varn", knowledgeStatus = "canon", sessionNumber = (int?)null, category = "characters_places" });
        _notion.Blocks[Root] = [ChildPage(page, "Ciudad de Varn sesión 4")];
        await SyncAsync();

        var link = (await LinksAsync()).Single();
        link.Should().BeEquivalentTo(new { TitleEdited = true, KnowledgeStatusEdited = true, SessionNumberEdited = false });
        var source = await WithDbAsync(db => db.Sources.AsNoTracking().SingleAsync());
        source.Title.Value.Should().Be("Varn");
        source.KnowledgeStatus.Should().Be(KnowledgeStatus.Canon);
        source.SessionNumber.Should().Be(4, "the session number was not edited, so it follows Notion's title");
        source.Category.Should().Be(SourceCategory.CharactersPlaces);
    }

    [Fact]
    public async Task AnEditCommittedWhileTheRunAppliesIsNotOverwrittenByTheRunsSnapshot()
    {
        var page = Id(2);
        _notion.Blocks[Root] = [ChildPage(page, "Ciudad de Varn")];
        _notion.Blocks[page] = [Paragraph("El puerto")];
        await SyncAsync();
        var sourceId = await SourceIdAsync(page);
        _notion.Blocks[Root] = [ChildPage(page, "Ciudad nueva")];
        _beforeStagedPage.Hook = () => PatchAsync(sourceId, new { title = "Varn" });

        await SyncAsync();

        (await LinksAsync()).Single().Should().BeEquivalentTo(new { TitleEdited = true, NotionTitle = "Ciudad nueva" });
        (await WithDbAsync(db => db.Sources.AsNoTracking().SingleAsync())).Title.Value.Should().Be("Varn");
    }

    [Fact]
    public async Task RemovingANotionSourceExcludesItsPageAndItsContentChangesOnlyThroughASync()
    {
        var page = Id(2);
        _notion.Blocks[Root] = [ChildPage(page, "Ciudad de Varn")];
        _notion.Blocks[page] = [Paragraph("El puerto")];
        await SyncAsync();
        var sourceId = await SourceIdAsync(page);

        using var form = new MultipartFormDataContent { { new StringContent("Otro texto"), "text" } };
        using var update = await _api.Client.PutAsync($"/api/campaigns/{_campaignId}/sources/{sourceId}/content", form);
        update.StatusCode.Should().Be(System.Net.HttpStatusCode.Conflict);
        (await update.Content.ReadFromJsonAsync<System.Text.Json.Nodes.JsonObject>())!["code"]!.GetValue<string>()
            .Should().Be("source_content_from_notion");

        using var removal = await _api.Client.DeleteAsync($"/api/campaigns/{_campaignId}/sources/{sourceId}");
        removal.StatusCode.Should().Be(System.Net.HttpStatusCode.NoContent);
        (await LinksAsync()).Single().IsExcluded.Should().BeTrue();

        var run = await SyncAsync();

        run.Should().BeEquivalentTo(new { Created = 0, Excluded = 1, Removed = 0 });
        (await WithDbAsync(db => db.Sources.CountAsync(source => source.RemovedAt == null))).Should().Be(0);
    }

    [Fact]
    public async Task AnExclusionDeletedWhileTheRunAppliesLeavesThePageForTheNextSync()
    {
        var page = Id(2);
        _notion.Blocks[Root] = [ChildPage(page, "Ciudad de Varn")];
        _notion.Blocks[page] = [Paragraph("El puerto")];
        await SyncAsync();
        using (var removal = await _api.Client.DeleteAsync($"/api/campaigns/{_campaignId}/sources/{await SourceIdAsync(page)}"))
        {
            removal.StatusCode.Should().Be(System.Net.HttpStatusCode.NoContent);
        }

        _beforeStagedPage.Hook = async () =>
        {
            using var included = await _api.Client.DeleteAsync($"/api/campaigns/{_campaignId}/notion/exclusions/{page}");
            included.StatusCode.Should().Be(System.Net.HttpStatusCode.NoContent);
        };

        var run = await SyncAsync();

        run.Should().BeEquivalentTo(new { State = NotionSyncRunState.Succeeded, Created = 0, Excluded = 1 }, "the run read the page as excluded");
        (await LinksAsync()).Should().ContainSingle().Which.Should().BeEquivalentTo(new { SourceId = (Guid?)null, IsExcluded = false });
        (await SyncAsync()).Created.Should().Be(1);
        (await WithDbAsync(db => db.Sources.CountAsync(source => source.RemovedAt == null))).Should().Be(1);
        (await LinksAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task AnIncludedPageStillKeepsThePagesUnderItWhenItsContainerCannotBeListed()
    {
        var region = Id(2);
        var city = Id(3);
        var tavern = Id(4);
        _notion.Blocks[Root] = [ChildPage(region, "Región")];
        _notion.Blocks[region] = [Paragraph("Montes"), ChildPage(city, "Ciudad")];
        _notion.Blocks[city] = [Paragraph("Puerto"), ChildPage(tavern, "Taberna")];
        _notion.Blocks[tavern] = [Paragraph("Cerveza")];
        await SyncAsync();
        await PatchAsync(await SourceIdAsync(city), new { title = "Varn" });
        using (var removal = await _api.Client.DeleteAsync($"/api/campaigns/{_campaignId}/sources/{await SourceIdAsync(city)}"))
        {
            removal.StatusCode.Should().Be(System.Net.HttpStatusCode.NoContent);
        }

        using (var included = await _api.Client.DeleteAsync($"/api/campaigns/{_campaignId}/notion/exclusions/{city}"))
        {
            included.StatusCode.Should().Be(System.Net.HttpStatusCode.NoContent);
        }

        (await LinksAsync()).Single(link => link.NotionPageId == city).Should().BeEquivalentTo(
            new { SourceId = (Guid?)null, IsExcluded = false, TitleEdited = false }, "the edits belonged to the removed source");
        _notion.BlockErrors[region] = NotionErrors.NotAccessible;

        var run = await SyncAsync();

        run.Should().BeEquivalentTo(new { State = NotionSyncRunState.Succeeded, Removed = 0 });
        (await WithDbAsync(db => db.Sources.Where(source => source.RemovedAt == null).Select(source => source.Title.Value).ToListAsync()))
            .Should().BeEquivalentTo("Región", "Taberna");
    }

    private async Task<string> SourceIdAsync(string notionPageId) =>
        (await LinksAsync()).Single(link => link.NotionPageId == notionPageId).SourceId!.Value.ToString();

    private async Task PatchAsync(string sourceId, object body)
    {
        using var response = await _api.Client.PatchAsJsonAsync($"/api/campaigns/{_campaignId}/sources/{sourceId}", body);
        response.StatusCode.Should().Be(System.Net.HttpStatusCode.OK);
    }

    /// <summary>Queues and runs one sync; only the latest run of a campaign is kept (`03`).</summary>
    private async Task<NotionSyncRun> SyncAsync()
    {
        await WithDbAsync(db => db.Database.ExecuteSqlRawAsync("DELETE FROM notion_sync_runs"));
        await QueueAsync();
        (await RunNextAsync()).Should().BeTrue();
        return await RunAsync();
    }

    /// <summary>Processes every queued version, which publishes it.</summary>
    private async Task PublishAsync()
    {
        var ingestion = _api.Services.GetRequiredService<SourceIngestionRunner>();
        while (await ingestion.RunNextAsync(IngestionJobKind.Process, CancellationToken.None))
        {
        }
    }

    private Task<List<NotionSourcePage>> LinksAsync() => WithDbAsync(db => db.NotionPages.AsNoTracking().ToListAsync());

    private Task<List<bool>> ProposesAutomaticallyAsync() => WithDbAsync(db => db.Database
        .SqlQueryRaw<bool>("""SELECT proposes_automatically AS "Value" FROM source_versions ORDER BY created_at, id""")
        .ToListAsync());

    private static Task<List<(string PageId, string Kind, string? Detail)>> WarningsAsync(NotionSyncRun run)
    {
        using var json = System.Text.Json.JsonDocument.Parse(run.Warnings);
        return Task.FromResult(json.RootElement.EnumerateArray()
            .Select(warning => (
                warning.GetProperty("notionPageId").GetString()!,
                warning.GetProperty("kind").GetString()!,
                warning.GetProperty("detail").ValueKind == System.Text.Json.JsonValueKind.Null ? null : warning.GetProperty("detail").GetRawText().Replace(" ", "", StringComparison.Ordinal)))
            .ToList());
    }

    private Task QueueAsync() => WithDbAsync(db =>
    {
        db.NotionSyncRuns.Add(NotionSyncRun.Create(_campaignId, Root, DateTimeOffset.UtcNow.AddSeconds(-1)));
        return db.SaveChangesAsync();
    });

    private Task<bool> RunNextAsync() => _api.Services.GetRequiredService<NotionSyncRunner>().RunNextAsync(CancellationToken.None);

    private Task<NotionSyncRun> RunAsync() => WithDbAsync(db => db.NotionSyncRuns.AsNoTracking().SingleAsync());

    private async Task<T> WithDbAsync<T>(Func<SourcesDbContext, Task<T>> action)
    {
        await using var scope = _api.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<SourcesDbContext>());
    }

    private async Task WithDbAsync(Func<SourcesDbContext, Task> action)
    {
        await using var scope = _api.Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<SourcesDbContext>());
    }

    /// <summary>Something to do once, as the run reads its first staged page to apply it.</summary>
    private sealed class BeforeStagedPage
    {
        public Func<Task>? Hook { get; set; }

        public async Task RunOnceAsync()
        {
            if (Hook is { } hook)
            {
                Hook = null;
                await hook();
            }
        }
    }

    private sealed class HookedSyncRepository(INotionSyncRepository inner, BeforeStagedPage before) : INotionSyncRepository
    {
        public Task<NotionSyncClaim> ClaimNextAsync(DateTimeOffset now, TimeSpan lease, int maxAttempts, CancellationToken cancellationToken) =>
            inner.ClaimNextAsync(now, lease, maxAttempts, cancellationToken);

        public Task<bool> StartReadingAsync(ClaimedNotionSyncRun run, CancellationToken cancellationToken) =>
            inner.StartReadingAsync(run, cancellationToken);

        public Task<bool> StageAsync(
            ClaimedNotionSyncRun run, NotionStagedPage page, int pagesFound, int pagesRead, DateTimeOffset leaseExpiresAt, DateTimeOffset now, CancellationToken cancellationToken) =>
            inner.StageAsync(run, page, pagesFound, pagesRead, leaseExpiresAt, now, cancellationToken);

        public Task<bool> FinishReadingAsync(
            ClaimedNotionSyncRun run, NotionReadSummary summary, DateTimeOffset leaseExpiresAt, DateTimeOffset now, CancellationToken cancellationToken) =>
            inner.FinishReadingAsync(run, summary, leaseExpiresAt, now, cancellationToken);

        public Task<IReadOnlyList<NotionStagedTitle>> StagedTitlesAsync(ClaimedNotionSyncRun run, CancellationToken cancellationToken) =>
            inner.StagedTitlesAsync(run, cancellationToken);

        public async Task<NotionStagedPage?> StagedPageAsync(ClaimedNotionSyncRun run, int ordinal, CancellationToken cancellationToken)
        {
            await before.RunOnceAsync();
            return await inner.StagedPageAsync(run, ordinal, cancellationToken);
        }

        public Task<IReadOnlyList<NotionSourcePage>> LinksAsync(Guid campaignId, CancellationToken cancellationToken) =>
            inner.LinksAsync(campaignId, cancellationToken);

        public Task<NotionSourcePage?> LinkAsync(Guid campaignId, string notionPageId, CancellationToken cancellationToken) =>
            inner.LinkAsync(campaignId, notionPageId, cancellationToken);

        public void AddLink(NotionSourcePage link) => inner.AddLink(link);

        public void DeleteLink(NotionSourcePage link) => inner.DeleteLink(link);

        public Task<bool> RecordAppliedAsync(
            ClaimedNotionSyncRun run, NotionApplySummary summary, DateTimeOffset leaseExpiresAt, DateTimeOffset now, CancellationToken cancellationToken) =>
            inner.RecordAppliedAsync(run, summary, leaseExpiresAt, now, cancellationToken);

        public Task<bool> SucceedAsync(ClaimedNotionSyncRun run, string rootTitle, DateTimeOffset now, CancellationToken cancellationToken) =>
            inner.SucceedAsync(run, rootTitle, now, cancellationToken);

        public Task RecordFailureAsync(
            ClaimedNotionSyncRun run, DateTimeOffset? retryAt, string? errorCode, DateTimeOffset now, CancellationToken cancellationToken) =>
            inner.RecordFailureAsync(run, retryAt, errorCode, now, cancellationToken);
    }
}
