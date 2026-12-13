using System.Diagnostics.Metrics;
using Api.Modules.Chat.Domain;

namespace Api.Modules.Chat.Application.Answering;

/// <summary>
/// Metrics of Chat turns. Tags carry outcomes, groundings and error codes only; never questions, answers or titles (`07`).
/// The dropped markers and removed sentences are the output checks `05` counts.
/// </summary>
public static class ChatTelemetry
{
    public const string Name = "Lorekeeper.Chat";

    private static readonly Meter Meter = new(Name);

    private static readonly Counter<long> Turns = Meter.CreateCounter<long>(
        "lorekeeper.chat.turns", unit: "{turn}", description: "Chat turns by outcome.");

    private static readonly Counter<long> DroppedMarkers = Meter.CreateCounter<long>(
        "lorekeeper.chat.dropped_markers", unit: "{marker}", description: "Citation markers outside the turn's evidence, dropped from answers.");

    private static readonly Counter<long> RemovedSentences = Meter.CreateCounter<long>(
        "lorekeeper.chat.removed_sentences", unit: "{sentence}", description: "Uncited sentences removed from answers.");

    public static void Completed(AnswerOutcome outcome)
    {
        Turns.Add(1, new("lorekeeper.chat.outcome", "completed"), new("lorekeeper.chat.grounding", outcome.Grounding == ChatGrounding.Cited ? "cited" : "limitation"));
        DroppedMarkers.Add(outcome.DroppedMarkers);
        RemovedSentences.Add(outcome.RemovedSentences);
    }

    public static void Failed(string errorCode) =>
        Turns.Add(1, new("lorekeeper.chat.outcome", "failed"), new("error.type", errorCode));
}
