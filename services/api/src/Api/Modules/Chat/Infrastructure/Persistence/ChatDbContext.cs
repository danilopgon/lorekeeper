using Api.Modules.Chat.Domain;
using Api.Modules.Chat.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Chat.Infrastructure.Persistence;

public sealed class ChatDbContext(DbContextOptions<ChatDbContext> options) : DbContext(options)
{
    public const string MigrationsHistoryTable = "__EFMigrationsHistory_Chat";

    public DbSet<ChatThread> Threads => Set<ChatThread>();
    public DbSet<ChatTurn> Turns => Set<ChatTurn>();
    public DbSet<ChatCitation> Citations => Set<ChatCitation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new ChatThreadConfiguration());
        modelBuilder.ApplyConfiguration(new ChatTurnConfiguration());
        modelBuilder.ApplyConfiguration(new ChatCitationConfiguration());
    }
}
