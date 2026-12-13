using Api.Common.Persistence;
using Api.Modules.Chat.Application;
using Api.Modules.Chat.Infrastructure.Persistence;
using Api.Modules.Chat.Infrastructure.Turns;
using Api.Modules.Chat.Presentation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Api.Modules.Chat;

public static class ChatModule
{
    public static IServiceCollection AddChatModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<ChatDbContext>(options =>
        {
            var connectionString = configuration.GetConnectionString("Campaigns")
                ?? throw new InvalidOperationException("Connection string 'Campaigns' is not configured.");
            options.UseNpgsql(connectionString, npgsql => npgsql
                .MigrationsHistoryTable(ChatDbContext.MigrationsHistoryTable)
                .TraceOnlyWithinOperations());
        });

        // After Sources: the migrate command applies module databases in registration order.
        services.AddModuleDatabase<ChatDbContext>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<ChatLookup>();
        services.AddScoped<IChatRepository, ChatRepository>();
        services.AddScoped<IChatQueries, ChatQueries>();

        services.AddOptions<ChatOptions>()
            .Bind(configuration.GetSection(ChatOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<ChatTurnRunner>();
        services.AddSingleton<IChatTurnRunner>(provider => provider.GetRequiredService<ChatTurnRunner>());
        services.AddHostedService<ChatTurnRecovery>();
        services.AddScoped<ChatTurnEventStream>();

        return services;
    }
}
