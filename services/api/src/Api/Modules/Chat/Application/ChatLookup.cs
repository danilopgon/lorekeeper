using Api.Common.Persistence;
using Api.Modules.Campaigns.Application;
using Api.Modules.Campaigns.Domain;
using Api.Modules.Chat.Domain;
using Api.Modules.Sources.Application;
using Api.SharedKernel;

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

public static class ChatTurnMapping
{
    /// <summary>A failed turn keeps its partial text and citations for diagnosis only; neither is returned (`06`).</summary>
    public static ChatTurnDto ToDto(ChatTurn turn, IEnumerable<ChatCitation> citations)
    {
        var failed = turn.State == ChatTurnState.Failed;
        return new ChatTurnDto(
            CanonicalUuid.Format(turn.Id),
            turn.Ordinal,
            turn.Question,
            turn.State switch
            {
                ChatTurnState.Streaming => ChatTurnStateDto.Streaming,
                ChatTurnState.Completed => ChatTurnStateDto.Completed,
                _ => ChatTurnStateDto.Failed
            },
            failed || string.IsNullOrEmpty(turn.Answer) ? null : turn.Answer,
            turn.State != ChatTurnState.Completed ? null : turn.Grounding == ChatGrounding.Cited ? ChatGroundingDto.Cited : ChatGroundingDto.Limitation,
            turn.State == ChatTurnState.Completed ? turn.Contradiction : [],
            failed ? [] : citations.Select(ToDto).ToList(),
            failed ? turn.ErrorCode : null,
            turn.CreatedAt,
            turn.CompletedAt);
    }

    public static ChatCitationDto ToDto(ChatCitation citation) => new(
        CanonicalUuid.Format(citation.Id),
        citation.Number,
        citation.Role == ChatCitationRole.Cited ? ChatCitationRoleDto.Cited : ChatCitationRoleDto.Closest,
        CanonicalUuid.Format(citation.SourceId),
        citation.SourceTitle,
        SnakeCaseEnumConverter<KnowledgeStatusDto>.Parse(citation.KnowledgeStatus),
        citation.SessionNumber,
        citation.HeadingPath,
        citation.StartLine,
        citation.EndLine,
        citation.Text,
        citation.Fact is { } fact
            ? new ChatCitedFactDto(CanonicalUuid.Format(fact.FactId), fact.Entity, fact.Key, fact.Value, fact.Edited)
            : null);
}
