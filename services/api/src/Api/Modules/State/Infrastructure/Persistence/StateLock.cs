using Microsoft.EntityFrameworkCore;

namespace Api.Modules.State.Infrastructure.Persistence;

public static class StateLock
{
    /// <summary>
    /// Serialises the writes to one campaign's entities, facts and proposals until the transaction ends. Row locks are not enough:
    /// unique names and cascades lock rows of other entities and proposals, so two writes could wait for each other.
    /// </summary>
    public static Task LockStateAsync(this StateDbContext dbContext, Guid campaignId, CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({"state:" + campaignId}, 0))", cancellationToken);
}
