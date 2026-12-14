using Api.Modules.Sources.Domain;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Api.Modules.Sources.Infrastructure.Ingestion;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;

namespace Integration.Modules.Sources;

/// <summary>Telemetry carries ids, counts and codes, never note content, titles or file names (`07`).</summary>
public sealed class IngestionTelemetryTests : IAsyncLifetime
{
    private readonly LockedCollection<Activity> _spans = new();
    private readonly LockedCollection<LogRecord> _logs = new();
    private SourcesApi _api = null!;

    public async Task InitializeAsync() =>
        _api = await SourcesApi.StartAsync(runWorker: false, configureServices: services => services.AddOpenTelemetry()
            .WithTracing(tracing => tracing.AddInMemoryExporter(_spans))
            .WithLogging(logging => logging.AddInMemoryExporter(_logs)));

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task AnIngestionJobIsTracedWithIdsAndOutcomeButNoContent()
    {
        var marker = Guid.NewGuid().ToString("N");
        var title = $"Titulo-{marker}";
        var text = $"Texto secreto {marker} sobre Mirela.";
        var campaignId = await _api.CreateCampaignAsync("Ash Crown");
        var sourceId = (await _api.PasteAsync(campaignId, title, text))["id"]!.GetValue<string>();

        (await _api.Services.GetRequiredService<SourceIngestionRunner>().RunNextAsync(IngestionJobKind.Process, CancellationToken.None)).Should().BeTrue();
        await _api.WaitForSourceAsync(campaignId, sourceId, source => source["availability"]!.GetValue<string>() == "available");
        ForceFlush();

        var job = _spans.Snapshot().Single(span =>
            span.Source.Name == IngestionTelemetry.Name && Equals(span.GetTagItem("lorekeeper.source.id")?.ToString(), sourceId));
        job.GetTagItem("lorekeeper.campaign.id")!.ToString().Should().Be(campaignId);
        job.GetTagItem("lorekeeper.job.outcome").Should().Be("published");
        job.GetTagItem("lorekeeper.job.attempt").Should().Be(1);
        // Test classes run in parallel and the tracer listens process-wide: keep this test's database only.
        var port = new NpgsqlConnectionStringBuilder(_api.Services.GetRequiredService<IConfiguration>().GetConnectionString("Campaigns")).Port;
        var database = _spans.Snapshot()
            .Where(span => span.Source.Name == "Npgsql" && Equals(span.GetTagItem("server.port"), port))
            .ToList();
        database.Should().Contain(span => span.ParentSpanId == job.SpanId, "the job's database calls are traced inside it");
        database.Should().OnlyContain(span => span.ParentSpanId != default, "commands outside an operation, such as startup migrations or idle polling, are not traced");

        TelemetryMustNotContain(marker);
    }

    [Fact]
    public async Task ImportsAndEditsLeaveNoFileNamesTitlesOrTextInTelemetry()
    {
        var marker = Guid.NewGuid().ToString("N");
        var campaignId = await _api.CreateCampaignAsync("Ash Crown");

        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes($"# Sesión\n\nTexto {marker}."));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "files", $"sesion-{marker}.md");
        form.Add(
            new StringContent(JsonSerializer.Serialize(new[] { new { title = $"Importada {marker}", category = (string?)null, knowledgeStatus = "unknown" } }), Encoding.UTF8, "application/json"),
            "metadata");
        using var import = await _api.Client.PostAsync($"/api/campaigns/{campaignId}/sources/imports", form);
        import.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var sourceId = (await import.Content.ReadFromJsonAsync<JsonObject>())!["items"]![0]!["source"]!["id"]!.GetValue<string>();

        (await _api.Services.GetRequiredService<SourceIngestionRunner>().RunNextAsync(IngestionJobKind.Process, CancellationToken.None)).Should().BeTrue();
        using var edit = await _api.Client.PatchAsync(
            $"/api/campaigns/{campaignId}/sources/{sourceId}",
            new StringContent(JsonSerializer.Serialize(new { title = $"Editada {marker}" }), Encoding.UTF8, "application/json"));
        edit.StatusCode.Should().Be(HttpStatusCode.OK);
        ForceFlush();

        _spans.Snapshot()
            .Where(span => span.Source.Name == IngestionTelemetry.Name && Equals(span.GetTagItem("lorekeeper.source.id")?.ToString(), sourceId))
            .Should().ContainSingle("the imported file was processed as one job");
        TelemetryMustNotContain(marker);
    }

    private void TelemetryMustNotContain(string marker)
    {
        var telemetry = _spans.Snapshot().SelectMany(Strings).Concat(_logs.Snapshot().SelectMany(Strings)).ToList();
        telemetry.Should().NotBeEmpty();
        telemetry.Should().NotContain(value => value.Contains(marker, StringComparison.Ordinal), "telemetry must not carry file names, titles or text");
    }

    private void ForceFlush()
    {
        _api.Services.GetRequiredService<TracerProvider>().ForceFlush();
        _api.Services.GetService<LoggerProvider>()?.ForceFlush();
    }

    /// <summary>
    /// The exporters add from other threads while a test reads: the tracer listens process-wide, so spans of test
    /// classes running in parallel keep arriving. Every access takes the same lock, so a snapshot never races an add.
    /// </summary>
    private sealed class LockedCollection<T> : ICollection<T>
    {
        private readonly List<T> _items = [];

        public int Count
        {
            get
            {
                lock (_items)
                {
                    return _items.Count;
                }
            }
        }

        public bool IsReadOnly => false;

        public List<T> Snapshot()
        {
            lock (_items)
            {
                return [.. _items];
            }
        }

        public void Add(T item)
        {
            lock (_items)
            {
                _items.Add(item);
            }
        }

        public void Clear()
        {
            lock (_items)
            {
                _items.Clear();
            }
        }

        public bool Contains(T item)
        {
            lock (_items)
            {
                return _items.Contains(item);
            }
        }

        public void CopyTo(T[] array, int arrayIndex)
        {
            lock (_items)
            {
                _items.CopyTo(array, arrayIndex);
            }
        }

        public bool Remove(T item)
        {
            lock (_items)
            {
                return _items.Remove(item);
            }
        }

        public IEnumerator<T> GetEnumerator() => Snapshot().GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static IEnumerable<string> Strings(Activity span) =>
        new[] { span.DisplayName, span.StatusDescription ?? "" }
            .Concat(span.TagObjects.Select(tag => $"{tag.Key}={tag.Value}"))
            .Concat(span.Events.SelectMany(spanEvent => spanEvent.Tags.Select(tag => $"{tag.Key}={tag.Value}")));

    private static IEnumerable<string> Strings(LogRecord log) =>
        new[] { log.FormattedMessage ?? "", log.Body ?? "", log.Exception?.ToString() ?? "" }
            .Concat(log.Attributes?.Select(attribute => $"{attribute.Key}={attribute.Value}") ?? []);
}
