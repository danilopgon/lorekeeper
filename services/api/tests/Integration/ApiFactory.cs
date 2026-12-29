using Api.Modules.Chat.Infrastructure.Turns;
using Api.Modules.Sources.Infrastructure.Ingestion;
using Api.Modules.Sources.Infrastructure.Notion;
using Api.Modules.State.Infrastructure.Proposals;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Integration;

internal static class ApiFactory
{
    /// <summary>
    /// A factory for tests without a database: no worker, observer or recovery touches the operator's local database.
    /// </summary>
    public static WebApplicationFactory<Program> WithoutBackgroundServices(this WebApplicationFactory<Program> factory) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(RemoveBackgroundServices));

    public static void RemoveBackgroundServices(IServiceCollection services)
    {
        services.Remove(services.Single(descriptor => descriptor.ImplementationType == typeof(SourceIngestionWorker)));
        services.Remove(services.Single(descriptor => descriptor.ImplementationType == typeof(ChatTurnRecovery)));
        services.Remove(services.Single(descriptor => descriptor.ImplementationType == typeof(NotionSyncWorker)));
        RemoveStateServices(services);
    }

    /// <summary>Without them no test calls a chat model because a source was published.</summary>
    public static void RemoveStateServices(IServiceCollection services)
    {
        services.Remove(services.Single(descriptor => descriptor.ImplementationType == typeof(StateProposalWorker)));
        services.Remove(services.Single(descriptor => descriptor.ImplementationType == typeof(PublishedSourceObserver)));
    }
}
