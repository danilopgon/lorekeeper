using Api.Modules.Sources.Application.Notion;
using Api.SharedKernel;
using FluentAssertions;

namespace Unit.Modules.Sources.Application.Notion;

public sealed class NotionTreeReaderTests
{
    private const string Root = "root";

    private sealed class FakeNotion : INotionReader
    {
        public Dictionary<string, Result<NotionPage>> Pages { get; } = new() { [Root] = new NotionPage(Root, "Campaña", false, []) };
        public Dictionary<string, Result<IReadOnlyList<NotionBlock>>> Blocks { get; } = [];
        public Dictionary<string, Result<IReadOnlyList<string>>> Databases { get; } = [];
        public Dictionary<string, Result<IReadOnlyList<NotionPage>>> Rows { get; } = [];
        public List<string> BlockReads { get; } = [];

        public Task<Result<NotionPage>> GetPageAsync(string pageId, CancellationToken cancellationToken) =>
            Task.FromResult(Pages.TryGetValue(pageId, out var page) ? page : NotionErrors.NotAccessible);

        public Task<Result<IReadOnlyList<NotionBlock>>> GetBlocksAsync(string pageId, CancellationToken cancellationToken)
        {
            BlockReads.Add(pageId);
            return Task.FromResult(Blocks.TryGetValue(pageId, out var blocks) ? blocks : Result<IReadOnlyList<NotionBlock>>.Success([]));
        }

        public Task<Result<IReadOnlyList<string>>> GetDataSourcesAsync(string databaseId, CancellationToken cancellationToken) =>
            Task.FromResult(Databases.TryGetValue(databaseId, out var sources) ? sources : NotionErrors.NotAccessible);

        public Task<Result<IReadOnlyList<NotionPage>>> QueryDataSourceAsync(string dataSourceId, CancellationToken cancellationToken) =>
            Task.FromResult(Rows.TryGetValue(dataSourceId, out var rows) ? rows : Result<IReadOnlyList<NotionPage>>.Success([]));

        public void Has(string pageId, params NotionBlock[] blocks) => Blocks[pageId] = blocks;
    }

    private static NotionBlock Page(string id, string title) => new(id, "child_page", [], [], ChildTitle: title);

    private static NotionBlock Database(string id) => new(id, "child_database", [], [], ChildTitle: "Base");

    private static NotionBlock Paragraph(string text) => new($"p-{text}", "paragraph", [new NotionText(text)], []);

    private static NotionBlock Toggle(params NotionBlock[] children) => new("toggle", "toggle", [new NotionText("Más")], children);

    /// <summary>A read tree with the pages the reader handed over, in order.</summary>
    private sealed record ReadTree(NotionTree Tree, IReadOnlyList<NotionReadPage> Pages)
    {
        public bool Incomplete => Tree.Incomplete;
        public IReadOnlySet<string> UnreadableContainers => Tree.UnreadableContainers;
        public IReadOnlyList<string> RootWarnings => Tree.RootWarnings;
        public string RootTitle => Tree.RootTitle;
    }

    private static async Task<Result<ReadTree>> Read(FakeNotion notion, int maxPages = 500)
    {
        var pages = new List<NotionReadPage>();
        var tree = await new NotionTreeReader(notion).ReadAsync(Root, maxPages, (page, _, _) =>
        {
            pages.Add(page);
            return Task.CompletedTask;
        }, CancellationToken.None);
        return tree.IsSuccess ? new ReadTree(tree.Value, pages) : tree.Error!;
    }

    [Fact]
    public async Task ChildPagesAnywhereInTheBlocksAndDatabaseRowsAreReadButNotTheRoot()
    {
        var notion = new FakeNotion();
        notion.Has(Root, Paragraph("índice"), Page("city", "Ciudad"), Database("sessions"));
        notion.Has("city", Paragraph("Varn"), Toggle(Page("tavern", "Taberna")), new NotionBlock("links", "link_to_page", [], []));
        notion.Has("tavern", Page("cellar", "Sótano"));
        notion.Databases["sessions"] = Result<IReadOnlyList<string>>.Success(["ds"]);
        notion.Rows["ds"] = Result<IReadOnlyList<NotionPage>>.Success(
        [
            new NotionPage("row1", "Sesión 3", false, [new NotionProperty("Estado", new NotionChoiceValue("Ocurrido"))]),
            new NotionPage("trashed", "Borrada", true, [])
        ]);

        var tree = (await Read(notion)).Value;

        tree.RootTitle.Should().Be("Campaña");
        tree.Pages.Select(page => (page.Id, page.ContainerId, page.Title)).Should().Equal(
            ("city", Root, "Ciudad"), ("row1", "sessions", "Sesión 3"), ("tavern", "city", "Taberna"), ("cellar", "tavern", "Sótano"));
        tree.Pages.Single(page => page.Id == "row1").Properties.Should().ContainSingle();
        tree.Pages.Single(page => page.Id == "city").Blocks.Should().HaveCount(3);
        tree.Incomplete.Should().BeFalse();
        tree.UnreadableContainers.Should().BeEmpty();
    }

    [Fact]
    public async Task APageReachedTwiceIsReadOnce()
    {
        var notion = new FakeNotion();
        notion.Has(Root, Page("a", "A"), Page("a", "A"));

        var tree = (await Read(notion)).Value;

        tree.Pages.Should().ContainSingle();
        notion.BlockReads.Should().Equal(Root, "a");
    }

    [Theory]
    [InlineData("not_accessible")]
    [InlineData("rejected")]
    public async Task ADatabaseNotionDoesNotReturnIsAWarningThatKeepsItsRows(string failure)
    {
        var notion = new FakeNotion();
        notion.Has(Root, Page("hub", "Índice"));
        notion.Has("hub", Database("linked"));
        notion.Databases["linked"] = failure == "rejected" ? NotionErrors.Rejected : NotionErrors.NotAccessible;

        var tree = (await Read(notion)).Value;

        tree.Incomplete.Should().BeFalse();
        tree.UnreadableContainers.Should().Equal("linked");
        tree.Pages.Single().Warnings.Should().Equal(NotionWarningKinds.DatabaseUnreadable);
    }

    [Fact]
    public async Task AWarningAboutTheRootsOwnBlocksIsKeptApart()
    {
        var notion = new FakeNotion();
        notion.Has(Root, Database("linked"));

        var tree = (await Read(notion)).Value;

        tree.RootWarnings.Should().Equal(NotionWarningKinds.DatabaseUnreadable);
    }

    [Fact]
    public async Task APageWhoseBlocksCannotBeListedIsKeptAsAnUnreadableContainer()
    {
        var notion = new FakeNotion();
        notion.Has(Root, Page("locked", "Cerrada"));
        notion.Blocks["locked"] = NotionErrors.NotAccessible;

        var tree = (await Read(notion)).Value;

        tree.Incomplete.Should().BeFalse();
        tree.UnreadableContainers.Should().Equal("locked");
        var page = tree.Pages.Single();
        page.Blocks.Should().BeNull();
        page.Warnings.Should().Equal(NotionWarningKinds.Unreadable);
    }

    [Fact]
    public async Task NotionUnavailableAnywhereMakesTheRunIncomplete()
    {
        var notion = new FakeNotion();
        notion.Has(Root, Page("a", "A"), Database("db"));
        notion.Blocks["a"] = NotionErrors.Unavailable;
        notion.Databases["db"] = NotionErrors.Unavailable;

        var tree = (await Read(notion)).Value;

        tree.Incomplete.Should().BeTrue();
        tree.UnreadableContainers.Should().BeEquivalentTo(["a", "db"]);
        tree.RootWarnings.Should().BeEmpty("an unavailable database is not a database Notion refuses to return");
    }

    [Fact]
    public async Task ADatabaseWithoutDataSourcesIsALinkedViewWithAWarning()
    {
        var notion = new FakeNotion();
        notion.Has(Root, Database("view"));
        notion.Databases["view"] = Result<IReadOnlyList<string>>.Success([]);

        var tree = (await Read(notion)).Value;

        tree.Incomplete.Should().BeFalse();
        tree.UnreadableContainers.Should().BeEquivalentTo(["view"], "a database that stops being shared answers the same way");
        tree.RootWarnings.Should().Equal(NotionWarningKinds.DatabaseUnreadable);
    }

    [Fact]
    public async Task UnavailableRowsMakeTheRunIncompleteWithoutAWarning()
    {
        var notion = new FakeNotion();
        notion.Has(Root, Database("db"));
        notion.Databases["db"] = Result<IReadOnlyList<string>>.Success(["ds"]);
        notion.Rows["ds"] = NotionErrors.Unavailable;

        var tree = (await Read(notion)).Value;

        tree.Incomplete.Should().BeTrue();
        tree.UnreadableContainers.Should().BeEquivalentTo(["db"]);
        tree.RootWarnings.Should().BeEmpty();
    }

    [Theory]
    [InlineData("notion_rejected")]
    [InlineData("notion_not_accessible")]
    public async Task RowsNotionRefusesAreSkippedWithAWarningAndKept(string code)
    {
        var notion = new FakeNotion();
        notion.Has(Root, Database("db"));
        notion.Databases["db"] = Result<IReadOnlyList<string>>.Success(["ds"]);
        notion.Rows["ds"] = code == NotionErrors.Rejected.Code ? NotionErrors.Rejected : NotionErrors.NotAccessible;

        var tree = (await Read(notion)).Value;

        tree.Incomplete.Should().BeFalse();
        tree.UnreadableContainers.Should().BeEquivalentTo(["db"]);
        tree.RootWarnings.Should().Equal(NotionWarningKinds.DatabaseUnreadable);
    }

    [Fact]
    public async Task MoreThanTheLimitFailsBeforeReadingTheRest()
    {
        var notion = new FakeNotion();
        notion.Has(Root, Page("a", "A"), Page("b", "B"), Page("c", "C"));

        var result = await Read(notion, maxPages: 2);

        result.Error.Should().Be(NotionSyncErrors.RootTooLarge);
        notion.BlockReads.Should().Equal(Root);
    }

    [Theory]
    [InlineData("not_accessible")]
    [InlineData("rejected")]
    [InlineData("trashed")]
    public async Task ARootThatCannotBeReadFailsTheRun(string failure)
    {
        var notion = new FakeNotion();
        notion.Pages[Root] = failure switch
        {
            "trashed" => new NotionPage(Root, "Campaña", true, []),
            "rejected" => NotionErrors.Rejected,
            _ => NotionErrors.NotAccessible
        };

        (await Read(notion)).Error.Should().Be(NotionSyncErrors.RootNotAccessible);
    }

    [Fact]
    public async Task ADatabaseRootAndAnInvalidTokenArePassedThrough()
    {
        var notion = new FakeNotion();
        notion.Pages[Root] = NotionErrors.NotAPage;
        (await Read(notion)).Error.Should().Be(NotionErrors.NotAPage);

        notion.Pages[Root] = new NotionPage(Root, "Campaña", false, []);
        notion.Has(Root, Page("a", "A"));
        notion.Blocks["a"] = NotionErrors.Unauthorized;
        (await Read(notion)).Error.Should().Be(NotionErrors.Unauthorized);
    }

    [Fact]
    public async Task ProgressCountsPagesFoundAndRead()
    {
        var notion = new FakeNotion();
        notion.Has(Root, Page("a", "A"), Page("b", "B"));
        notion.Has("a", Page("c", "C"));
        var progress = new List<NotionReadProgress>();

        var tree = await new NotionTreeReader(notion).ReadAsync(Root, 500, (_, step, _) =>
        {
            progress.Add(step);
            return Task.CompletedTask;
        }, CancellationToken.None);

        progress.Should().Equal(new NotionReadProgress(3, 1), new NotionReadProgress(3, 2), new NotionReadProgress(3, 3));
        tree.Value.PagesRead.Should().Be(3);
    }
}
