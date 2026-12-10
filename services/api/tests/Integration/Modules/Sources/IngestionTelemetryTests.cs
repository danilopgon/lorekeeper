using System.Diagnostics;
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
    private readonly List<Activity> _spans = [];
    private readonly List<LogRecord> _logs = [];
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

        (await _api.Services.GetRequiredService<SourceIngestionRunner>().RunNextAsync(CancellationToken.None)).Should().BeTrue();
        await _api.WaitForSourceAsync(campaignId, sourceId, source => source["availability"]!.GetValue<string>() == "available");
        ForceFlush();

        var job = Snapshot(_spans).Single(span =>
            span.Source.Name == IngestionTelemetry.Name && Equals(span.GetTagItem("lorekeeper.source.id")?.ToString(), sourceId));
        job.GetTagItem("lorekeeper.campaign.id")!.ToString().Should().Be(campaignId);
        job.GetTagItem("lorekeeper.job.outcome").Should().Be("published");
        job.GetTagItem("lorekeeper.job.attempt").Should().Be(1);
        // Test classes run in parallel and the tracer listens process-wide: keep this test's database only.
        var port = new NpgsqlConnectionStringBuilder(_api.Services.GetRequiredService<IConfiguration>().GetConnectionString("Campaigns")).Port;
        var database = Snapshot(_spans)
            .Where(span => span.Source.Name == "Npgsql" && Equals(span.GetTagItem("server.port"), port))
            .ToList();
        database.Should().Contain(span => span.ParentSpanId == job.SpanId, "the job's database calls are traced inside it");
        database.Should().OnlyContain(span => span.ParentSpanId != default, "commands outside an operation, such as startup migrations or idle polling, are not traced");

        var telemetry = Snapshot(_spans).SelectMany(Strings).Concat(Snapshot(_logs).SelectMany(Strings)).ToList();
        telemetry.Should().NotBeEmpty();
        telemetry.Should().NotContain(value => value.Contains(marker, StringComparison.Ordinal), "telemetry must not carry titles or text");
    }

    private void ForceFlush()
    {
        _api.Services.GetRequiredService<TracerProvider>().ForceFlush();
        _api.Services.GetService<LoggerProvider>()?.ForceFlush();
    }

    private static List<T> Snapshot<T>(List<T> items)
    {
        lock (items)
        {
            return [.. items];
        }
    }

    private static IEnumerable<string> Strings(Activity span) =>
        new[] { span.DisplayName, span.StatusDescription ?? "" }
            .Concat(span.TagObjects.Select(tag => $"{tag.Key}={tag.Value}"))
            .Concat(span.Events.SelectMany(spanEvent => spanEvent.Tags.Select(tag => $"{tag.Key}={tag.Value}")));

    private static IEnumerable<string> Strings(LogRecord log) =>
        new[] { log.FormattedMessage ?? "", log.Body ?? "", log.Exception?.ToString() ?? "" }
            .Concat(log.Attributes?.Select(attribute => $"{attribute.Key}={attribute.Value}") ?? []);
}
