using Api.Modules.Campaigns.Application;
using Api.Modules.Campaigns.Domain;
using Api.Modules.Chat.Domain;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.Chat.Application;

/// <summary>Resolves the ids of a Chat request; campaign errors come first, as on every campaign route (`06`).</summary>
public sealed class ChatLookup(ICampaignQueries campaigns)
{
    public async Task<Result<Guid>> FindCampaignAsync(string campaignId, CancellationToken cancellationToken)
    {
        var campaign = CampaignIdParser.Parse(campaignId);
        if (!campaign.IsSuccess)
        {
            return campaign.Error!;
        }

        return await campaigns.GetByIdAsync(campaign.Value, cancellationToken) is null
            ? CampaignIdParser.NotFound
            : campaign.Value;
    }

    public async Task<Result<(Guid CampaignId, Guid ThreadId)>> FindThreadKeyAsync(
        string campaignId, string threadId, CancellationToken cancellationToken)
    {
        var campaign = await FindCampaignAsync(campaignId, cancellationToken);
        if (!campaign.IsSuccess)
        {
            return campaign.Error!;
        }

        var thread = ChatThreadIdParser.Parse(threadId);
        return thread.IsSuccess ? (campaign.Value, thread.Value) : thread.Error!;
    }
}

public static class ChatThreadMapping
{
    public static ChatThreadSummaryDto ToSummary(ChatThread thread) => new(
        CanonicalUuid.Format(thread.Id),
        CanonicalUuid.Format(thread.CampaignId),
        thread.Title,
        thread.CreatedAt,
        thread.LastActivityAt);
}
