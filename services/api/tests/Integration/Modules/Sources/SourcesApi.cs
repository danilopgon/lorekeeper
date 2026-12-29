using Api.Common.Ai;
using Api.Common.Persistence;
using Api.Modules.Sources.Infrastructure.Ingestion;
using Integration.Common.Ai.Fakes;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.PostgreSql;

namespace Integration.Modules.Sources;

internal sealed class SourcesApi : IAsyncDisposable
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder(TestPostgres.Image)
        .WithDatabase("lorekeeper_tests")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    private WebApplicationFactory<Program> _factory = null!;

    public HttpClient Client { get; private set; } = null!;

    public IServiceProvider Services => _factory.Services;

    public static async Task<SourcesApi> StartAsync(
        bool runWorker = true,
        Action<IServiceCollection>? configureServices = null,
        bool useKestrel = false,
        bool proposeState = false,
        IReadOnlyDictionary<string, string>? settings = null)
    {
        var api = new SourcesApi();
        await api._postgres.StartAsync();
        api._factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Campaigns", api._postgres.GetConnectionString());
            builder.UseSetting("Sources:Ingestion:PollInterval", "00:00:00.050");
            builder.UseSetting("Sources:Ingestion:RetryBaseDelay", "00:00:00");
            builder.UseSetting("State:Proposals:PollInterval", "00:00:00.050");
            builder.UseSetting("State:Proposals:RetryBaseDelay", "00:00:00");
            builder.UseSetting("State:Proposals:ResubscribeDelay", "00:00:00.200");
            if (useKestrel)
            {
                // An explicit dynamic port: without it Kestrel may fall back to 127.0.0.1:5000, and parallel test
                // classes then collide on it.
                builder.UseSetting(WebHostDefaults.ServerUrlsKey, "http://127.0.0.1:0");
            }

            builder.UseSetting("Sources:Events:PingInterval", "00:00:00.100");
            foreach (var (key, value) in settings ?? new Dictionary<string, string>())
            {
                builder.UseSetting(key, value);
            }

            builder.ConfigureTestServices(services =>
            {
                // Embed jobs follow every publication; the fake keeps them off any real provider (`05`, Vector retrieval).
                services.Replace(ServiceDescriptor.Singleton<IEmbeddingGenerator>(new FakeEmbeddingGenerator()));
                if (!runWorker)
                {
                    services.Remove(services.Single(descriptor => descriptor.ImplementationType == typeof(SourceIngestionWorker)));
                }

                if (!proposeState)
                {
                    ApiFactory.RemoveStateServices(services);
                }

                configureServices?.Invoke(services);
            });
        });

        if (useKestrel)
        {
            api._factory.UseKestrel();
            api._factory.StartServer();
        }

        await api._factory.Services.MigrateModuleDatabasesAsync();
        api.Client = useKestrel
            ? new HttpClient { BaseAddress = new Uri(KestrelAddress(api._factory.Services)) }
            : api._factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        return api;
    }

    private static string KestrelAddress(IServiceProvider services) =>
        services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.First();

    public async Task<string> CreateCampaignAsync(string name)
    {
        using var response = await Client.PostAsJsonAsync("/api/campaigns", new { name });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<string>();
    }

    public async Task<JsonObject> PasteAsync(string campaignId, string title, string text)
    {
        using var response = await Client.PostAsJsonAsync($"/api/campaigns/{campaignId}/sources/pastes", new { title, text });
        response.StatusCode.Should().Be(System.Net.HttpStatusCode.Accepted);
        return (await response.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    /// <summary>Imports one file and returns the new source's id.</summary>
    public async Task<string> ImportAsync(string campaignId, string fileName, string text, string title)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(text));
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "files", fileName);
        form.Add(
            new StringContent(
                System.Text.Json.JsonSerializer.Serialize(new[] { new { title, category = (string?)null, knowledgeStatus = "unknown" } }),
                System.Text.Encoding.UTF8,
                "application/json"),
            "metadata");

        using var response = await Client.PostAsync($"/api/campaigns/{campaignId}/sources/imports", form);
        response.StatusCode.Should().Be(System.Net.HttpStatusCode.Accepted);
        var item = (await response.Content.ReadFromJsonAsync<JsonObject>())!["items"]![0]!;
        item["outcome"]!.GetValue<string>().Should().Be("accepted", item.ToJsonString());
        return item["source"]!["id"]!.GetValue<string>();
    }

    public Task<JsonObject> WaitUntilAvailableAsync(string campaignId, string sourceId) =>
        WaitForSourceAsync(campaignId, sourceId, source => source["availability"]!.GetValue<string>() == "available");

    public async Task<JsonArray> ListAsync(string campaignId) =>
        (await Client.GetFromJsonAsync<JsonArray>($"/api/campaigns/{campaignId}/sources"))!;

    public async Task<JsonObject> WaitForSourceAsync(
        string campaignId, string sourceId, Func<JsonObject, bool> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(15));
        while (true)
        {
            var source = (await ListAsync(campaignId)).OfType<JsonObject>().Single(item => item["id"]!.GetValue<string>() == sourceId);
            if (condition(source))
            {
                return source;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Source never reached the expected state; last seen: {source.ToJsonString()}");
            }

            await Task.Delay(50);
        }
    }

    public async ValueTask DisposeAsync()
    {
        Client?.Dispose();
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        await _postgres.DisposeAsync();
    }
}
