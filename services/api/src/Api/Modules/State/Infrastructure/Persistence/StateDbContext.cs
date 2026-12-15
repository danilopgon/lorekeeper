using Api.Modules.State.Domain;
using Api.Modules.State.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.State.Infrastructure.Persistence;

public sealed class StateDbContext(DbContextOptions<StateDbContext> options) : DbContext(options)
{
    public const string MigrationsHistoryTable = "__EFMigrationsHistory_State";

    public DbSet<StateEntity> Entities => Set<StateEntity>();
    public DbSet<StateFact> Facts => Set<StateFact>();
    public DbSet<StateProposal> Proposals => Set<StateProposal>();
    public DbSet<StateProposalRun> Runs => Set<StateProposalRun>();
    public DbSet<SeenSourceVersion> SeenVersions => Set<SeenSourceVersion>();
    public DbSet<StateActivation> Activations => Set<StateActivation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new StateEntityConfiguration());
        modelBuilder.ApplyConfiguration(new StateEntityNameConfiguration());
        modelBuilder.ApplyConfiguration(new StateFactConfiguration());
        modelBuilder.ApplyConfiguration(new StateProposalConfiguration());
        modelBuilder.ApplyConfiguration(new StateProposalRunConfiguration());
        modelBuilder.ApplyConfiguration(new SeenSourceVersionConfiguration());
        modelBuilder.ApplyConfiguration(new StateActivationConfiguration());
    }
}
