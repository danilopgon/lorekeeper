using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Api.Modules.State.Application.Proposing;

/// <summary>Spans and metrics of proposal runs. Tags carry ids, counts, outcomes and error codes only; never names, values or text (`07`).</summary>
public static class StateProposalTelemetry
{
    public const string Name = "Lorekeeper.State.Proposals";
    public const string RunActivity = "state.proposal_run";

    public static readonly ActivitySource ActivitySource = new(Name);

    private static readonly Meter Meter = new(Name);

    private static readonly Counter<long> Runs = Meter.CreateCounter<long>(
        "lorekeeper.state.proposal_runs", unit: "{run}", description: "Proposal run attempts by outcome.");

    private static readonly Counter<long> Changes = Meter.CreateCounter<long>(
        "lorekeeper.state.proposed_changes", unit: "{change}", description: "Changes read by completed runs: proposed, repeated or invalid.");

    public static Activity? StartRun(ClaimedProposalRun run) =>
        ActivitySource.StartActivity(RunActivity, ActivityKind.Internal)?
            .SetTag("lorekeeper.run.id", run.RunId)
            .SetTag("lorekeeper.campaign.id", run.CampaignId)
            .SetTag("lorekeeper.source.id", run.SourceId)
            .SetTag("lorekeeper.run.attempt", run.Attempts);

    public static void Read(int proposed, int repeated, int invalid)
    {
        Changes.Add(proposed, new KeyValuePair<string, object?>("lorekeeper.change.outcome", "proposed"));
        Changes.Add(repeated, new KeyValuePair<string, object?>("lorekeeper.change.outcome", "repeated"));
        Changes.Add(invalid, new KeyValuePair<string, object?>("lorekeeper.change.outcome", "invalid"));
    }

    public static void Finished(Activity? activity, string outcome)
    {
        activity?.SetTag("lorekeeper.run.outcome", outcome);
        Runs.Add(1, new KeyValuePair<string, object?>("lorekeeper.run.outcome", outcome));
    }

    /// <param name="errorType">The exception's type name, or the AI provider's error code; never a message.</param>
    public static void Failed(Activity? activity, string errorType, bool retried)
    {
        activity?.SetTag("error.type", errorType).SetStatus(ActivityStatusCode.Error);
        Finished(activity, retried ? "retry_scheduled" : "failed");
    }

    /// <summary>A run whose last attempt crashed and was failed when its lease expired; it has no span of its own.</summary>
    public static void Exhausted() => Finished(null, "exhausted");
}
