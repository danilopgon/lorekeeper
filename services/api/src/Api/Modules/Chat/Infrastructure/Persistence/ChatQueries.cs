using Api.Modules.Chat.Application;
using Api.Modules.Chat.Domain;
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
            turns.Select(turn => ChatTurnMapping.ToDto(turn, citations[turn.Id])).ToList());
    }

    public Task<ChatCitation?> GetCitationAsync(Guid campaignId, Guid citationId, CancellationToken cancellationToken) =>
        (from citation in dbContext.Citations.AsNoTracking()
         join turn in dbContext.Turns.AsNoTracking() on citation.TurnId equals turn.Id
         where citation.Id == citationId && citation.CampaignId == campaignId && turn.State != ChatTurnState.Failed
         select citation)
        .SingleOrDefaultAsync(cancellationToken);
}
