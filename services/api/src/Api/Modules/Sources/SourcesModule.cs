using Api.Common.Persistence;
using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.ConfigureNotionRoot;
using Api.Modules.Sources.Application.FindContentMatches;
using Api.Modules.Sources.Application.SearchSources;
using Api.Modules.Sources.Application.ImportSources;
using Api.Modules.Sources.Application.ListSources;
using Api.Modules.Sources.Application.Notion;
using Api.Modules.Sources.Application.PasteSource;
using Api.Modules.Sources.Application.ProcessSourceVersion;
using Api.Modules.Sources.Application.SyncNotion;
using Api.Modules.Sources.Application.UpdateSourceContent;
using Api.Modules.Sources.Infrastructure.Persistence;
using Api.Modules.Sources.Application.SourceEvents;
using Api.Modules.Sources.Infrastructure.Events;
using Api.Modules.Sources.Infrastructure.Ingestion;
using Api.Modules.Sources.Infrastructure.Notion;
using Api.Modules.Sources.Presentation;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Api.Modules.Sources;

public static class SourcesModule
{
    public static IServiceCollection AddSourcesModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<SourcesDbContext>(options =>
        {
            var connectionString = configuration.GetConnectionString("Campaigns")
                ?? throw new InvalidOperationException("Connection string 'Campaigns' is not configured.");
            options.UseNpgsql(connectionString, npgsql => npgsql
                .UseVector()
                .MigrationsHistoryTable(SourcesDbContext.MigrationsHistoryTable)
                .TraceOnlyWithinOperations());
        });

        services.AddModuleDatabase<SourcesDbContext>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<ISourceRepository, SourceRepository>();
        services.AddScoped<ISourceQueries, SourceQueries>();
        services.AddScoped<SourceLookup>();
        services.AddScoped<IValidator<ImportSourcesCommand>, ImportSourcesValidator>();
        services.AddScoped<IValidator<FindContentMatchesQuery>, FindContentMatchesValidator>();
        services.AddScoped<IValidator<SearchSourcesQuery>, SearchSourcesValidator>();
        services.AddScoped<IValidator<UpdateSourceContentCommand>, UpdateSourceContentValidator>();

        services.Configure<SourceEventsOptions>(configuration.GetSection(SourceEventsOptions.SectionName));
        services.AddSingleton<SourceEventHub>();
        services.AddSingleton<ISourceEvents>(provider => provider.GetRequiredService<SourceEventHub>());
        services.AddSingleton<ISourceEventStream>(provider => provider.GetRequiredService<SourceEventHub>());
        services.AddSingleton<ISourceChanges>(provider => provider.GetRequiredService<SourceEventHub>());
        services.AddSingleton<NotionSyncEventHub>();
        services.AddSingleton<INotionSyncEvents>(provider => provider.GetRequiredService<NotionSyncEventHub>());
        services.AddSingleton<INotionSyncEventStream>(provider => provider.GetRequiredService<NotionSyncEventHub>());

        services.Configure<SourceIngestionOptions>(configuration.GetSection(SourceIngestionOptions.SectionName));
        services.AddScoped<IngestionJobQueue>();
        services.AddSingleton<SourceIngestionRunner>();
        services.AddHostedService<SourceIngestionWorker>();

        services.AddOptions<NotionOptions>()
            .Bind(configuration.GetSection(NotionOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<NotionRateGate>();
        services.AddHttpClient<INotionReader, NotionApiClient>(client =>
        {
            client.BaseAddress = NotionApiClient.BaseAddress;
            client.Timeout = Timeout.InfiniteTimeSpan; // each attempt has Notion:Timeout
        });
        services.AddScoped<NotionTreeReader>();
        services.AddSingleton<INotionSettings, NotionSettings>();
        services.AddScoped<INotionRepository, NotionRepository>();
        services.AddScoped<INotionQueries, NotionQueries>();
        services.AddScoped<IValidator<ConfigureNotionRootCommand>, ConfigureNotionRootValidator>();

        services.AddOptions<NotionSyncOptions>()
            .Bind(configuration.GetSection(NotionSyncOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddScoped<INotionSyncRepository, NotionSyncRepository>();
        services.AddScoped<NotionSyncApplier>();
        services.AddSingleton<NotionSyncRunner>();
        services.AddHostedService<NotionSyncWorker>();

        return services;
    }
}
