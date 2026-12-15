using Api.Common.Persistence;
using Api.Modules.State.Application;
using Api.Modules.State.Infrastructure.Persistence;
using Api.Modules.State.Infrastructure.Proposals;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Api.Modules.State;

public static class StateModule
{
    public static IServiceCollection AddStateModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<StateDbContext>(options =>
        {
            var connectionString = configuration.GetConnectionString("Campaigns")
                ?? throw new InvalidOperationException("Connection string 'Campaigns' is not configured.");
            options.UseNpgsql(connectionString, npgsql => npgsql
                .MigrationsHistoryTable(StateDbContext.MigrationsHistoryTable)
                .TraceOnlyWithinOperations());
        });

        // After Campaigns: the migrate command applies module databases in registration order.
        services.AddModuleDatabase<StateDbContext>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IStateProposalRepository, StateProposalRepository>();

        services.AddOptions<StateProposalOptions>()
            .Bind(configuration.GetSection(StateProposalOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddScoped<StateProposalRunQueue>();
        services.AddSingleton<StateProposalRunner>();
        services.AddHostedService<StateProposalWorker>();
        services.AddHostedService<PublishedSourceObserver>();

        return services;
    }
}
