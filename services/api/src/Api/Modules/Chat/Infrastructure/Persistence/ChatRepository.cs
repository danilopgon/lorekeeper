using Api.Modules.Chat.Application;
using Api.Modules.Chat.Domain;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Chat.Infrastructure.Persistence;

public sealed class ChatRepository(ChatDbContext dbContext) : IChatRepository
{
    public void Add(ChatThread thread) => dbContext.Threads.Add(thread);

    public Task<ChatThread?> FindThreadAsync(Guid campaignId, Guid threadId, CancellationToken cancellationToken) =>
        dbContext.Threads.SingleOrDefaultAsync(thread => thread.Id == threadId && thread.CampaignId == campaignId, cancellationToken);

    public void Delete(ChatThread thread) => dbContext.Threads.Remove(thread);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => dbContext.SaveChangesAsync(cancellationToken);
}
