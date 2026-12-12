using Api.Modules.Campaigns.Application;
using Api.Modules.Campaigns.Domain;
using Api.Modules.Chat.Domain;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.Chat.Application;

public interface IChatRepository
{
    void Add(ChatThread thread);

    Task<ChatThread?> FindThreadAsync(Guid campaignId, Guid threadId, CancellationToken cancellationToken);

    void Delete(ChatThread thread);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}
