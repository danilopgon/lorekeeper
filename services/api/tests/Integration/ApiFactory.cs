using Api.Modules.Chat.Infrastructure.Turns;
using Api.Modules.Sources.Infrastructure.Ingestion;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Integration;

internal static class ApiFactory
{
    /// <summary>
    /// A factory for tests without a database: neither the ingestion worker nor the Chat turn recovery touches the
    /// operator's local database.
    /// </summary>
    public static WebApplicationFactory<Program> WithoutBackgroundServices(this WebApplicationFactory<Program> factory) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(RemoveBackgroundServices));

    public static void RemoveBackgroundServices(IServiceCollection services)
    {
        services.Remove(services.Single(descriptor => descriptor.ImplementationType == typeof(SourceIngestionWorker)));
        services.Remove(services.Single(descriptor => descriptor.ImplementationType == typeof(ChatTurnRecovery)));
    }
}
