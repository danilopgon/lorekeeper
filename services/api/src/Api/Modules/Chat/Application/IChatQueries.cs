using Api.Modules.Chat.Domain;

namespace Api.Modules.Chat.Application;

public interface IChatQueries
{
    /// <summary>The campaign's threads, newest activity first.</summary>
    Task<IReadOnlyList<ChatThreadSummaryDto>> ListThreadsAsync(Guid campaignId, CancellationToken cancellationToken);

    /// <summary>The thread with its turns in order and each turn's citations, or null when the campaign has no such thread.</summary>
    Task<ChatThreadDto?> GetThreadAsync(Guid campaignId, Guid threadId, CancellationToken cancellationToken);

    /// <summary>The campaign's citation, or null when there is none or its turn failed, since a failed turn shows none.</summary>
    Task<ChatCitation?> GetCitationAsync(Guid campaignId, Guid citationId, CancellationToken cancellationToken);
}
