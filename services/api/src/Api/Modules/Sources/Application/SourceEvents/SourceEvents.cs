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

public sealed record SourceSignal(SourceKey Source, bool IsRemoval);
