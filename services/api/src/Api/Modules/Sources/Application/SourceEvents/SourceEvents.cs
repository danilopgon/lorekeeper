using Api.Common.Events;

namespace Api.Modules.Sources.Application.SourceEvents;

/// <summary>Announces committed source changes to live subscribers (ADR-010). Call it only after the change is saved.</summary>
public interface ISourceEvents
{
    void Changed(SourceKey source);

    void Removed(SourceKey source);
}

/// <summary>Live source signals of one campaign, from the moment of subscription until cancellation.</summary>
public interface ISourceEventStream
{
    IAsyncEnumerable<SourceSignal> SubscribeAsync(Guid campaignId, CancellationToken cancellationToken);
}

/// <summary>Live source signals of every campaign, for another module that follows sources in the same process.</summary>
public interface ISourceChanges
{
    /// <summary>
    /// Registers at once, so a caller that then reads the sources' state misses no later change. The reader completes
    /// when the subscriber falls behind; subscribe and read the state again to catch up (ADR-010).
    /// </summary>
    ISignalSubscription<SourceSignal> SubscribeToAll();
}

public sealed record SourceSignal(SourceKey Source, bool IsRemoval);

/// <summary>
/// Announces that a campaign's Notion sync run changed: its state, its counts or which run is the latest (`06`,
/// <c>notion-sync-changed</c>). Call it only after the change is committed.
/// </summary>
public interface INotionSyncEvents
{
    void Changed(Guid campaignId);
}

/// <summary>
/// Live Notion run signals of one campaign. Pending signals coalesce into one, since a subscriber reads the latest run
/// when it handles a signal.
/// </summary>
public interface INotionSyncEventStream
{
    IAsyncEnumerable<NotionSyncSignal> SubscribeAsync(Guid campaignId, CancellationToken cancellationToken);
}

public sealed record NotionSyncSignal(Guid CampaignId);
