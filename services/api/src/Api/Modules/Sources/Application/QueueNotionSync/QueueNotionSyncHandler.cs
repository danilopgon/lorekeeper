using Api.Modules.Sources.Application.Notion;
using Api.Modules.Sources.Application.SourceEvents;
using Api.Modules.Sources.Domain;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.Sources.Application.QueueNotionSync;

/// <summary>Queues a sync of the campaign's configured root (`06`, <c>POST /notion/syncs</c>).</summary>
public sealed class QueueNotionSyncHandler(
    SourceLookup lookup,
    INotionSettings settings,
    INotionRepository notion,
    INotionQueries queries,
    INotionSyncEvents events,
    TimeProvider timeProvider) : IRequestHandler<QueueNotionSyncCommand, Result<NotionSyncRunDto>>
{
    public async Task<Result<NotionSyncRunDto>> Handle(QueueNotionSyncCommand command, CancellationToken cancellationToken)
    {
        var campaignId = await lookup.FindCampaignAsync(command.CampaignId, cancellationToken);
        if (!campaignId.IsSuccess)
        {
            return campaignId.Error!;
        }

        if (!settings.IsConfigured)
        {
            return NotionErrors.NotConfigured;
        }

        if (await notion.FindConnectionAsync(campaignId.Value, cancellationToken) is not { } connection)
        {
            return NotionConnectionErrors.RootNotConfigured;
        }

        var run = NotionSyncRun.Create(campaignId.Value, connection.RootPageId, timeProvider.GetUtcNow());
        if (!await notion.QueueRunAsync(run, connection.RootPageId, cancellationToken))
        {
            return NotionConnectionErrors.SyncInProgress;
        }

        events.Changed(campaignId.Value);
        return await queries.LastRunAsync(campaignId.Value, cancellationToken)
            ?? throw new InvalidOperationException("A queued Notion sync run must be readable after it is saved.");
    }
}

public sealed record QueueNotionSyncCommand(string CampaignId) : IRequest<Result<NotionSyncRunDto>>;
