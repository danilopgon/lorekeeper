using Api.Modules.Sources.Application.Notion;
using Api.Modules.Sources.Application.SyncNotion;
using Api.Modules.Sources.Domain;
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
    private SourcesApi _api = null!;
    private Guid _campaignId;

    public async Task InitializeAsync()
    {
        _api = await SourcesApi.StartAsync(configureServices: services =>
        {
            services.Remove(services.Single(descriptor => descriptor.ImplementationType == typeof(NotionSyncWorker)));
            services.Replace(ServiceDescriptor.Scoped<INotionReader>(_ => _notion));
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
        (await _api.ListAsync(_campaignId.ToString())).Should().BeEmpty("applying comes in slice 3b");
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

    /// <summary>A workspace each test describes, with a hook to look at the database while a run reads.</summary>
    private sealed class FakeNotionReader : INotionReader
    {
        public Dictionary<string, Result<NotionPage>> Pages { get; } = [];

        public Dictionary<string, IReadOnlyList<NotionBlock>> Blocks { get; } = [];

        public Dictionary<string, IReadOnlyList<string>> DataSources { get; } = [];

        public Dictionary<string, IReadOnlyList<NotionPage>> Rows { get; } = [];

        public Func<string, Task> BeforeBlocks { get; set; } = _ => Task.CompletedTask;

        public Task<Result<NotionPage>> GetPageAsync(string pageId, CancellationToken cancellationToken) =>
            Task.FromResult(Pages.TryGetValue(pageId, out var page) ? page : NotionErrors.NotAccessible);

        public async Task<Result<IReadOnlyList<NotionBlock>>> GetBlocksAsync(string pageId, CancellationToken cancellationToken)
        {
            await BeforeBlocks(pageId);
            return Result<IReadOnlyList<NotionBlock>>.Success(Blocks.TryGetValue(pageId, out var blocks) ? blocks : []);
        }

        public Task<Result<IReadOnlyList<string>>> GetDataSourcesAsync(string databaseId, CancellationToken cancellationToken) =>
            Task.FromResult(DataSources.TryGetValue(databaseId, out var sources)
                ? Result<IReadOnlyList<string>>.Success(sources)
                : NotionErrors.NotAccessible);

        public Task<Result<IReadOnlyList<NotionPage>>> QueryDataSourceAsync(string dataSourceId, CancellationToken cancellationToken) =>
            Task.FromResult(Rows.TryGetValue(dataSourceId, out var rows)
                ? Result<IReadOnlyList<NotionPage>>.Success(rows)
                : NotionErrors.NotAccessible);
    }
}
