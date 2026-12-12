using Api.Modules.Campaigns.Application;
using Api.Modules.Campaigns.Domain;
using Api.Modules.Chat.Domain;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.Chat.Application;

public interface IChatQueries
{
    /// <summary>The campaign's threads, newest activity first.</summary>
    Task<IReadOnlyList<ChatThreadSummaryDto>> ListThreadsAsync(Guid campaignId, CancellationToken cancellationToken);

    /// <summary>The thread with its turns in order and each turn's citations, or null when the campaign has no such thread.</summary>
    Task<ChatThreadDto?> GetThreadAsync(Guid campaignId, Guid threadId, CancellationToken cancellationToken);
}
