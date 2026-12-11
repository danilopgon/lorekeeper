using System.Diagnostics;
using System.Diagnostics.Metrics;
using Api.Modules.Sources.Application.ProcessSourceVersion;
using Api.Modules.Sources.Domain;

namespace Api.Modules.Sources.Infrastructure.Ingestion;

/// <summary>
/// Spans and metrics of ingestion jobs. Tags carry ids, attempts, outcomes, exception types and error codes only;
/// never titles, file names or text (`07`).
/// </summary>
public static class IngestionTelemetry
{
    public const string Name = "Lorekeeper.Sources.Ingestion";
    public const string JobActivity = "ingestion.job";

    public static readonly ActivitySource ActivitySource = new(Name);

    private static readonly Meter Meter = new(Name);

    private static readonly Counter<long> Jobs = Meter.CreateCounter<long>(
        "lorekeeper.ingestion.jobs", unit: "{job}", description: "Ingestion job attempts by outcome.");

    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>(
        "lorekeeper.ingestion.job.duration", unit: "s", description: "Duration of an ingestion job attempt.");

    public static Activity? StartJob(Guid jobId, Guid campaignId, Guid sourceId, int attempt, IngestionJobKind kind = IngestionJobKind.Process) =>
        ActivitySource.StartActivity(JobActivity, ActivityKind.Internal)?
            .SetTag("lorekeeper.job.id", jobId)
            .SetTag("lorekeeper.job.kind", kind == IngestionJobKind.Embed ? "embed" : "process")
            .SetTag("lorekeeper.campaign.id", campaignId)
            .SetTag("lorekeeper.source.id", sourceId)
            .SetTag("lorekeeper.job.attempt", attempt);

    public static void Finished(Activity? activity, ProcessSourceVersionOutcome result, TimeSpan elapsed)
    {
        var outcome = result switch
        {
            ProcessSourceVersionOutcome.Published => "published",
            ProcessSourceVersionOutcome.Embedded => "embedded",
            ProcessSourceVersionOutcome.Discarded => "discarded",
            _ => throw new ArgumentOutOfRangeException(nameof(result), result, "Unmapped ingestion outcome.")
        };
        activity?.SetTag("lorekeeper.job.outcome", outcome);
        Record(outcome, elapsed);
    }

    /// <param name="errorType">The exception's type name, or the AI provider's error code; never a message.</param>
    /// <param name="retried">Whether the job was queued again rather than failed for good.</param>
    /// <remarks>The outcome describes the attempt; a removal committed meanwhile means nothing is recorded for the job.</remarks>
    public static void Failed(Activity? activity, string errorType, bool retried, string? errorCode, TimeSpan elapsed)
    {
        var outcome = retried ? "retry_scheduled" : "failed";
        activity?
            .SetTag("lorekeeper.job.outcome", outcome)
            .SetTag("error.type", errorType)
            .SetTag("lorekeeper.error.code", errorCode)
            .SetStatus(ActivityStatusCode.Error);
        Record(outcome, elapsed);
    }

    /// <summary>A job whose last attempt crashed and was failed when its lease expired; it has no span of its own.</summary>
    /// <remarks>Counted only: it has no measured duration, so it stays out of the duration histogram.</remarks>
    public static void Exhausted() => Jobs.Add(1, new KeyValuePair<string, object?>("lorekeeper.job.outcome", "exhausted"));

    private static void Record(string outcome, TimeSpan elapsed)
    {
        var tag = new KeyValuePair<string, object?>("lorekeeper.job.outcome", outcome);
        Jobs.Add(1, tag);
        Duration.Record(elapsed.TotalSeconds, tag);
    }
}
