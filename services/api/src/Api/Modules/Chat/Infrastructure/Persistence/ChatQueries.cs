using Api.Common.Persistence;
using Api.Modules.Chat.Application;
using Api.Modules.Chat.Domain;
using Api.Modules.Sources.Application;
using Api.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Chat.Infrastructure.Persistence;

public sealed class ChatQueries(ChatDbContext dbContext) : IChatQueries
{
    public async Task<IReadOnlyList<ChatThreadSummaryDto>> ListThreadsAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        var threads = await dbContext.Threads.AsNoTracking()
            .Where(thread => thread.CampaignId == campaignId)
            .OrderByDescending(thread => thread.LastActivityAt)
            .ThenByDescending(thread => thread.CreatedAt)
            .ThenBy(thread => thread.Id)
            .ToListAsync(cancellationToken);

        return threads.Select(ChatThreadMapping.ToSummary).ToList();
    }

    public async Task<ChatThreadDto?> GetThreadAsync(Guid campaignId, Guid threadId, CancellationToken cancellationToken)
    {
        var thread = await dbContext.Threads.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == threadId && candidate.CampaignId == campaignId, cancellationToken);
        if (thread is null)
        {
            return null;
        }

        var turns = await dbContext.Turns.AsNoTracking()
            .Where(turn => turn.ThreadId == threadId && turn.CampaignId == campaignId)
            .OrderBy(turn => turn.Ordinal)
            .ToListAsync(cancellationToken);

        var turnIds = turns.Select(turn => turn.Id).ToList();
        var citations = (await dbContext.Citations.AsNoTracking()
                .Where(citation => citation.CampaignId == campaignId && turnIds.Contains(citation.TurnId))
                .OrderBy(citation => citation.Position)
                .ToListAsync(cancellationToken))
            .ToLookup(citation => citation.TurnId);

        var summary = ChatThreadMapping.ToSummary(thread);
        return new ChatThreadDto(
            summary.Id,
            summary.CampaignId,
            summary.Title,
            summary.CreatedAt,
            summary.LastActivityAt,
            turns.Select(turn => ToDto(turn, citations[turn.Id])).ToList());
    }

    private static ChatTurnDto ToDto(ChatTurn turn, IEnumerable<ChatCitation> citations)
    {
        // A failed turn keeps its partial text for diagnosis only; it is never returned (`06`).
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
            failed ? [] : citations.Select(ToDto).ToList(),
            failed ? turn.ErrorCode : null,
            turn.CreatedAt,
            turn.CompletedAt);
    }

    private static ChatCitationDto ToDto(ChatCitation citation) => new(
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
        citation.Text);
}
