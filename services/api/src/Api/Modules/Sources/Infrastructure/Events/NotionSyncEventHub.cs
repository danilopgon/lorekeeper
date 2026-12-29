using Api.Common.Events;
using Api.Modules.Sources.Application.SourceEvents;

namespace Api.Modules.Sources.Infrastructure.Events;

/// <summary>Notion run signals per campaign; a run emits one per page, so each subscriber keeps only one pending.</summary>
public sealed class NotionSyncEventHub : INotionSyncEvents, INotionSyncEventStream
{
    private readonly CampaignSignalHub<NotionSyncSignal> _signals = new(coalesce: true);

    public void Changed(Guid campaignId) => _signals.Publish(campaignId, new NotionSyncSignal(campaignId));

    public IAsyncEnumerable<NotionSyncSignal> SubscribeAsync(Guid campaignId, CancellationToken cancellationToken) =>
        _signals.SubscribeAsync(campaignId, cancellationToken);

    public int SubscriberCount(Guid campaignId) => _signals.SubscriberCount(campaignId);
}
