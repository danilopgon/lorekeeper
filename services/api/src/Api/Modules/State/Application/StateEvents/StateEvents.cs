namespace Api.Modules.State.Application.StateEvents;

/// <summary>Announces committed changes of the state or of its proposal runs (ADR-010). Call it only after the change is saved.</summary>
public interface IStateEvents
{
    /// <param name="sourceId">The source whose run or proposals changed, or null when the change belongs to none.</param>
    void Changed(Guid campaignId, Guid? sourceId);
}

/// <summary>Live state signals of one campaign, from the moment of subscription until cancellation.</summary>
public interface IStateEventStream
{
    IAsyncEnumerable<StateSignal> SubscribeAsync(Guid campaignId, CancellationToken cancellationToken);
}

public sealed record StateSignal(Guid CampaignId, Guid? SourceId);
