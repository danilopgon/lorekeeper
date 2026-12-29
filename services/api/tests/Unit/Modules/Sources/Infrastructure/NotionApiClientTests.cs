using System.Net;
using System.Text;
using Api.Modules.Sources.Application.Notion;
using Api.Modules.Sources.Infrastructure.Notion;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Unit.Modules.Sources.Infrastructure;

public sealed class NotionApiClientTests
{
    private sealed class StubNotion(Func<HttpRequestMessage, int, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Path, string? Body, string? Version, string? Auth)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.Method, request.RequestUri!.PathAndQuery, body,
                request.Headers.TryGetValues("Notion-Version", out var version) ? version.Single() : null,
                request.Headers.Authorization?.ToString()));
            return respond(request, Requests.Count);
        }
    }

    private static NotionOptions Options(string? token = "secret-token", int maxRetries = 2) => new()
    {
        Token = token,
        MaxRetries = maxRetries,
        RetryBaseDelay = TimeSpan.Zero,
        RequestsPerSecond = 10,
        Timeout = TimeSpan.FromSeconds(5)
    };

    private static (NotionApiClient Client, StubNotion Stub) Client(Func<HttpRequestMessage, int, HttpResponseMessage> respond, NotionOptions? options = null)
    {
        var stub = new StubNotion(respond);
        var settings = Microsoft.Extensions.Options.Options.Create(options ?? Options());
        var http = new HttpClient(stub) { BaseAddress = NotionApiClient.BaseAddress };
        return (new NotionApiClient(http, settings, new NotionRateGate(settings, TimeProvider.System), TimeProvider.System), stub);
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Status(HttpStatusCode status) => Json("""{"object":"error"}""", status);

    private const string RichText = """[{"type":"text","plain_text":"Varn","annotations":{"bold":true}}]""";

    private static string BlockJson(string id, string type, string content, bool hasChildren = false) =>
        $$"""{"object":"block","id":"{{id}}","type":"{{type}}","has_children":{{(hasChildren ? "true" : "false")}},"{{type}}":{{content}}}""";

    private static string ListJson(string results, string? next = null) =>
        $$"""{"object":"list","results":[{{results}}],"has_more":{{(next is null ? "false" : "true")}},"next_cursor":{{(next is null ? "null" : $"\"{next}\"")}}}""";

    [Fact]
    public async Task RequestsCarryTheTokenAndThePinnedVersion()
    {
        var (client, stub) = Client((_, _) => Json(ListJson("")));

        await client.GetBlocksAsync("page-1", CancellationToken.None);

        var request = stub.Requests.Single();
        request.Version.Should().Be("2026-12-01");
        request.Auth.Should().Be("Bearer secret-token");
        request.Path.Should().Be("/v1/blocks/page-1/children?page_size=100");
    }

    [Fact]
    public async Task WithoutATokenNothingIsSent()
    {
        var (client, stub) = Client((_, _) => throw new InvalidOperationException(), Options(token: " "));

        (await client.GetPageAsync("p", CancellationToken.None)).Error.Should().Be(NotionErrors.NotConfigured);
        stub.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task BlocksArePagedAndReadAtEveryLevelButNotInsideSubpages()
    {
        var (client, stub) = Client((request, _) => request.RequestUri!.PathAndQuery switch
        {
            "/v1/blocks/page/children?page_size=100" => Json(ListJson(
                BlockJson("toggle", "toggle", $$"""{"rich_text":{{RichText}}}""", hasChildren: true), next: "c2")),
            "/v1/blocks/page/children?page_size=100&start_cursor=c2" => Json(ListJson(
                BlockJson("sub", "child_page", """{"title":"Taberna"}""", hasChildren: true) + ","
                + BlockJson("row", "table_row", $$"""{"cells":[{{RichText}},[]]}"""))),
            "/v1/blocks/toggle/children?page_size=100" => Json(ListJson(BlockJson("p", "paragraph", $$"""{"rich_text":{{RichText}}}"""))),
            var other => throw new InvalidOperationException(other)
        });

        var blocks = (await client.GetBlocksAsync("page", CancellationToken.None)).Value;

        blocks.Select(block => block.Type).Should().Equal("toggle", "child_page", "table_row");
        blocks[0].Text.Should().Equal(new NotionText("Varn", Bold: true));
        blocks[0].Children.Single().Type.Should().Be("paragraph");
        blocks[1].ChildTitle.Should().Be("Taberna");
        blocks[1].Children.Should().BeEmpty();
        blocks[2].Cells.Should().HaveCount(2);
        stub.Requests.Should().HaveCount(3);
    }

    [Fact]
    public async Task ASyncedCopyOfAnUnsharedOriginalIsMarkedUnreadable()
    {
        var (client, _) = Client((request, _) => request.RequestUri!.AbsolutePath switch
        {
            "/v1/blocks/page/children" => Json(ListJson(BlockJson("copy", "synced_block", """{"synced_from":{"type":"block_id","block_id":"x"}}""", hasChildren: true))),
            _ => Status(HttpStatusCode.NotFound)
        });

        var blocks = (await client.GetBlocksAsync("page", CancellationToken.None)).Value;

        blocks.Single().Unreadable.Should().BeTrue();
    }

    [Fact]
    public async Task ASyncedCopyListedWithoutChildrenIsMarkedUnreadable()
    {
        var (client, stub) = Client((_, _) => Json(ListJson(
            BlockJson("copy", "synced_block", """{"synced_from":{"type":"block_id","block_id":"x"}}""") + ","
            + BlockJson("original", "synced_block", """{"synced_from":null}"""))));

        var blocks = (await client.GetBlocksAsync("page", CancellationToken.None)).Value;

        blocks.Select(block => block.Unreadable).Should().Equal(true, false);
        stub.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task APageHasItsTitleTrashFlagAndProperties()
    {
        const string page = """
            {"object":"page","id":"row","in_trash":false,"properties":{
              "Nombre":{"id":"title","type":"title","title":[{"type":"text","plain_text":"Sesión 3"}]},
              "Estado":{"id":"e","type":"select","select":{"name":"Ocurrido"}},
              "Etapa":{"id":"st","type":"status","status":null},
              "Sesión":{"id":"s","type":"number","number":4},
              "Fecha":{"id":"f","type":"date","date":{"start":"2026-10-12","end":null}},
              "Hecho":{"id":"h","type":"checkbox","checkbox":true},
              "Web":{"id":"w","type":"url","url":"https://example.com"},
              "Etiquetas":{"id":"t","type":"multi_select","multi_select":[{"name":"puerto"}]},
              "Lugares":{"id":"l","type":"relation","relation":[{"id":"faro"}],"has_more":false},
              "Doble":{"id":"d","type":"formula","formula":{"type":"number","number":8}},
              "Jugadores":{"id":"j","type":"people","people":[{"object":"user","id":"u"}]}
            }}
            """;
        var (client, _) = Client((_, _) => Json(page));

        var parsed = (await client.GetPageAsync("row", CancellationToken.None)).Value;

        parsed.Title.Should().Be("Sesión 3");
        parsed.InTrash.Should().BeFalse();
        parsed.Properties.Should().Equal(
            new NotionProperty("Estado", new NotionChoiceValue("Ocurrido")),
            new NotionProperty("Etapa", new NotionChoiceValue(null)),
            new NotionProperty("Sesión", new NotionNumberValue(4)),
            new NotionProperty("Fecha", new NotionDateValue("2026-10-12", null)),
            new NotionProperty("Hecho", new NotionCheckboxValue(true)),
            new NotionProperty("Web", new NotionPlainValue("https://example.com")),
            new NotionProperty("Etiquetas", parsed.Properties[6].Value),
            new NotionProperty("Lugares", parsed.Properties[7].Value),
            new NotionProperty("Doble", new NotionIgnoredValue("formula")),
            new NotionProperty("Jugadores", new NotionIgnoredValue("people")));
        ((NotionChoicesValue)parsed.Properties[6].Value).Names.Should().Equal("puerto");
        ((NotionRelationValue)parsed.Properties[7].Value).PageIds.Should().Equal("faro");
    }

    [Fact]
    public async Task ACutRelationIsReadWholeThroughThePropertyEndpoint()
    {
        const string page = """
            {"object":"page","id":"row","in_trash":false,"properties":{
              "Lugares":{"id":"a%3Fb","type":"relation","relation":[{"id":"a"}],"has_more":true}}}
            """;
        var (client, stub) = Client((request, _) => request.RequestUri!.PathAndQuery switch
        {
            "/v1/pages/row" => Json(page),
            "/v1/pages/row/properties/a%3Fb?page_size=100" => Json(ListJson("""{"object":"property_item","type":"relation","relation":{"id":"a"}}""", next: "n")),
            "/v1/pages/row/properties/a%3Fb?page_size=100&start_cursor=n" => Json(ListJson("""{"object":"property_item","type":"relation","relation":{"id":"b"}}""")),
            var other => throw new InvalidOperationException(other)
        });

        var parsed = (await client.GetPageAsync("row", CancellationToken.None)).Value;

        ((NotionRelationValue)parsed.Properties.Single().Value).PageIds.Should().Equal("a", "b");
        stub.Requests.Should().HaveCount(3);
    }

    [Fact]
    public async Task ACutTitleIsReadWholeThroughThePropertyEndpoint()
    {
        const string page = """
            {"object":"page","id":"row","in_trash":false,"properties":{
              "Nombre":{"id":"title","type":"title","title":[{"type":"text","plain_text":"Varn y"}],"has_more":true}}}
            """;
        const string item = """{"object":"property_item","type":"title","title":{"type":"text","plain_text":"TEXT"}}""";
        var (client, _) = Client((request, _) => request.RequestUri!.PathAndQuery switch
        {
            "/v1/pages/row" => Json(page),
            "/v1/pages/row/properties/title?page_size=100" => Json(ListJson(item.Replace("TEXT", "Varn y ", StringComparison.Ordinal), next: "n")),
            "/v1/pages/row/properties/title?page_size=100&start_cursor=n" => Json(ListJson(item.Replace("TEXT", "El faro", StringComparison.Ordinal))),
            var other => throw new InvalidOperationException(other)
        });

        var parsed = (await client.GetPageAsync("row", CancellationToken.None)).Value;

        parsed.Title.Should().Be("Varn y El faro");
        parsed.Properties.Should().BeEmpty();
    }

    private sealed class CutShortContent : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            await stream.WriteAsync(Encoding.UTF8.GetBytes("""{"object":"list","res"""));
            throw new IOException("The connection was reset.");
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult<Stream>(new CutShortStream());
    }

    private sealed class CutShortStream : MemoryStream
    {
        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("The connection was reset.");

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<int>(new IOException("The connection was reset."));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromException<int>(new IOException("The connection was reset."));
    }

    [Fact]
    public async Task ABodyCutShortIsTransient()
    {
        var (client, stub) = Client((_, call) => call == 1
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new CutShortContent() }
            : Json(ListJson("")));

        (await client.GetBlocksAsync("p", CancellationToken.None)).IsSuccess.Should().BeTrue();
        stub.Requests.Should().HaveCount(2);
    }

    [Fact]
    public async Task ABodyCutShortBeyondTheRetriesIsUnavailable()
    {
        var (client, _) = Client((_, _) => new HttpResponseMessage(HttpStatusCode.OK) { Content = new CutShortContent() }, Options(maxRetries: 0));

        (await client.GetBlocksAsync("p", CancellationToken.None)).Error.Should().Be(NotionErrors.Unavailable);
    }

    [Fact]
    public async Task APropertyIdThatWouldChangeThePathFails()
    {
        const string page = """
            {"object":"page","id":"row","in_trash":false,"properties":{
              "Lugares":{"id":"../x?y","type":"relation","relation":[],"has_more":true}}}
            """;
        var (client, stub) = Client((_, _) => Json(page));

        (await client.GetPageAsync("row", CancellationToken.None)).Error.Should().Be(NotionErrors.Failed);
        stub.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task ADatabaseIdOnThePagesRouteIsNotAPage()
    {
        var (client, _) = Client((request, _) => request.RequestUri!.AbsolutePath.StartsWith("/v1/databases/", StringComparison.Ordinal)
            ? Json("""{"object":"database","id":"db","data_sources":[]}""")
            : Status(HttpStatusCode.BadRequest));

        (await client.GetPageAsync("db", CancellationToken.None)).Error.Should().Be(NotionErrors.NotAPage);
    }

    private const string Schema = """
        {"object":"data_source","id":"ds","properties":{
          "Nombre":{"id":"title","type":"title"},"Estado ¿?":{"id":"e%3F","type":"select"},
          "Doble":{"id":"d","type":"formula"},"Jugadores":{"id":"j","type":"people"}}}
        """;

    [Fact]
    public async Task DataSourcesAreQueriedPageByPageAskingForTheirReadableProperties()
    {
        const string row = """{"object":"page","id":"ROW","in_trash":false,"properties":{"Nombre":{"id":"title","type":"title","title":[]}}}""";
        var (client, stub) = Client((request, call) => request.RequestUri!.AbsolutePath switch
        {
            "/v1/databases/db" => Json("""{"object":"database","id":"db","data_sources":[{"id":"ds","name":"Sesiones"}]}"""),
            "/v1/data_sources/ds" => Json(Schema),
            "/v1/data_sources/ds/query" when call == 3 => Json(ListJson(row.Replace("ROW", "r1", StringComparison.Ordinal), next: "c")),
            "/v1/data_sources/ds/query" => Json(ListJson(row.Replace("ROW", "r2", StringComparison.Ordinal))),
            var other => throw new InvalidOperationException(other)
        });

        var sources = (await client.GetDataSourcesAsync("db", CancellationToken.None)).Value;
        var rows = (await client.QueryDataSourceAsync(sources.Single(), CancellationToken.None)).Value;

        rows.Select(page => page.Id).Should().Equal("r1", "r2");
        stub.Requests[2].Method.Should().Be(HttpMethod.Post);
        stub.Requests[2].Path.Should().Be("/v1/data_sources/ds/query?filter_properties=Nombre&filter_properties=Estado%20%C2%BF%3F");
        stub.Requests[2].Body.Should().Be("""{"page_size":100,"result_type":"page"}""");
        stub.Requests[3].Body.Should().Be("""{"page_size":100,"result_type":"page","start_cursor":"c"}""");
    }

    [Fact]
    public async Task AQueryNotionStoppedEarlyIsUnavailable()
    {
        var (client, _) = Client((request, _) => request.RequestUri!.AbsolutePath == "/v1/data_sources/ds"
            ? Json(Schema)
            : Json("""{"object":"list","results":[],"has_more":false,"next_cursor":null,"request_status":{"type":"incomplete","incomplete_reason":"query_result_limit_reached"}}"""));

        (await client.QueryDataSourceAsync("ds", CancellationToken.None)).Error.Should().Be(NotionErrors.Unavailable);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task TransientFailuresAreRetried(HttpStatusCode transient)
    {
        var (client, stub) = Client((_, call) => call < 3 ? Status(transient) : Json(ListJson("")));

        (await client.GetBlocksAsync("p", CancellationToken.None)).IsSuccess.Should().BeTrue();
        stub.Requests.Should().HaveCount(3);
    }

    [Fact]
    public async Task ARetryAfterIsHonoured()
    {
        var (client, _) = Client((_, call) =>
        {
            if (call > 1)
            {
                return Json(ListJson(""));
            }

            var limited = Status(HttpStatusCode.TooManyRequests);
            limited.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMilliseconds(300));
            return limited;
        });

        var started = DateTimeOffset.UtcNow;
        (await client.GetBlocksAsync("p", CancellationToken.None)).IsSuccess.Should().BeTrue();
        (DateTimeOffset.UtcNow - started).Should().BeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(250));
    }

    [Fact]
    public async Task TransientFailuresBeyondTheRetriesAreUnavailable()
    {
        var (client, stub) = Client((_, _) => Status(HttpStatusCode.ServiceUnavailable), Options(maxRetries: 1));

        (await client.GetBlocksAsync("p", CancellationToken.None)).Error.Should().Be(NotionErrors.Unavailable);
        stub.Requests.Should().HaveCount(2);
    }

    [Fact]
    public async Task ATimeoutIsTransient()
    {
        var options = Options(maxRetries: 0);
        options.Timeout = TimeSpan.FromMilliseconds(50);
        var (client, _) = Client((_, _) =>
        {
            Thread.Sleep(10);
            throw new TaskCanceledException();
        }, options);

        (await client.GetBlocksAsync("p", CancellationToken.None)).Error.Should().Be(NotionErrors.Unavailable);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "notion_unauthorized")]
    [InlineData(HttpStatusCode.Forbidden, "notion_not_accessible")]
    [InlineData(HttpStatusCode.NotFound, "notion_not_accessible")]
    [InlineData(HttpStatusCode.BadRequest, "notion_rejected")]
    [InlineData(HttpStatusCode.Conflict, "notion_sync_failed")]
    public async Task OtherStatusesAreMappedWithoutRetry(HttpStatusCode status, string code)
    {
        var (client, stub) = Client((_, _) => Status(status));

        (await client.GetBlocksAsync("p", CancellationToken.None)).Error!.Code.Should().Be(code);
        stub.Requests.Should().ContainSingle();
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"object":"page","id":"x"}""")]
    [InlineData("""{"object":"list","results":[{"object":"block"}]}""")]
    public async Task AResponseThatDoesNotParseFails(string body)
    {
        var (client, _) = Client((_, _) => Json(body));

        (await client.GetBlocksAsync("p", CancellationToken.None)).Error.Should().Be(NotionErrors.Failed);
    }

    [Fact]
    public async Task TheRateGateSpacesRequests()
    {
        var time = new FakeTimeProvider();
        var gate = new NotionRateGate(Microsoft.Extensions.Options.Options.Create(new NotionOptions { RequestsPerSecond = 2 }), time);

        await gate.WaitAsync(CancellationToken.None);
        var second = gate.WaitAsync(CancellationToken.None);
        await Task.Delay(50);
        second.IsCompleted.Should().BeFalse();

        time.Advance(TimeSpan.FromMilliseconds(500));
        await second.WaitAsync(TimeSpan.FromSeconds(5));
    }
}
