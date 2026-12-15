using Api.Modules.Campaigns.Application;
using Api.Modules.Campaigns.Domain;
using Api.Modules.State.Domain;
using Api.SharedKernel;

namespace Api.Modules.State.Application;

/// <summary>Resolves the ids of a State request; campaign errors come first, as on every campaign route (`06`).</summary>
public sealed class StateLookup(ICampaignQueries campaigns)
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

    public async Task<Result<(Guid CampaignId, Guid Id)>> FindKeyAsync(
        string campaignId, StateId kind, string id, CancellationToken cancellationToken)
    {
        var campaign = await FindCampaignAsync(campaignId, cancellationToken);
        if (!campaign.IsSuccess)
        {
            return campaign.Error!;
        }

        var parsed = kind.Parse(id);
        return parsed.IsSuccess ? (campaign.Value, parsed.Value) : parsed.Error!;
    }
}
