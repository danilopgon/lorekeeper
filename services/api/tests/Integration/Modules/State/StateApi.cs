using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Api.Common.Ai;
using Api.Modules.State.Application.ObservePublishedSources;
using Api.Modules.State.Infrastructure.Persistence;
using Api.Modules.State.Infrastructure.Proposals;
using Api.SharedKernel;
using FluentAssertions;
using Integration.Common.Ai.Fakes;
using Integration.Modules.Sources;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Integration.Modules.State;

/// <summary>The API with PostgreSQL, the ingestion worker and a chat model each test scripts.</summary>
internal sealed class StateApi : IAsyncDisposable
{
    private StateApi(SourcesApi sources, FakeChatModel chat)
    {
        Sources = sources;
        Chat = chat;
    }

    public SourcesApi Sources { get; }

    public FakeChatModel Chat { get; }

    /// <summary>What the model answers; by default a proposal that Mirela died, cited to the first fragment.</summary>
    public Func<ChatPrompt, Result<ChatReply>> Reply { get; set; } = _ => Proposes(Change("Mirela Vos", "estado", "muerta"));

    /// <param name="automatic">Whether State's own worker and observer run; otherwise the test drives each step.</param>
    public static async Task<StateApi> StartAsync(bool automatic = false, Action<IServiceCollection>? configureServices = null, bool useKestrel = false)
    {
        StateApi? api = null;
        var chat = new FakeChatModel(prompt => api!.Reply(prompt));
        var sources = await SourcesApi.StartAsync(
            configureServices: services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IChatModel>(chat));
                configureServices?.Invoke(services);
            },
            useKestrel: useKestrel,
            proposeState: automatic);
        api = new StateApi(sources, chat);

        // The database's clock writes the cut-off and the API's clock stamps publications; a wide gap keeps skew out of the tests.
        await api.QueryAsync(db => db.Database.ExecuteSqlRawAsync("UPDATE state_activation SET enabled_at = enabled_at - interval '1 hour'"));
        return api;
    }

    public static Result<ChatReply> Proposes(params object[] changes) =>
        new ChatReply(FakeChatModel.ModelName, JsonSerializer.Serialize(new { propuestas = changes }));

    public static object Change(string entidad, string clave, string valor, int fragmento = 1, string tipo = "npc", string? coincide = null) =>
        new { entidad, tipo, clave, valor, fragmento, coincide };

    public Task<string> CreateCampaignAsync(string name) => Sources.CreateCampaignAsync(name);

    public async Task<string> PublishAsync(
        string campaignId, string text, string title = "Crónica", string knowledgeStatus = "occurred", int? sessionNumber = 5)
    {
        using var response = await Sources.Client.PostAsJsonAsync(
            $"/api/campaigns/{campaignId}/sources/pastes", new { title, text, knowledgeStatus, sessionNumber });
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var sourceId = (await response.Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<string>();
        await Sources.WaitUntilAvailableAsync(campaignId, sourceId);
        return sourceId;
    }

    public async Task UpdateAsync(string campaignId, string sourceId, string text)
    {
        using var form = new MultipartFormDataContent { { new StringContent(text), "text" } };
        using var response = await Sources.Client.PutAsync($"/api/campaigns/{campaignId}/sources/{sourceId}/content", form);
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        await Sources.WaitForSourceAsync(campaignId, sourceId, source => source["processing"] is null);
    }

    public async Task EditAsync(string campaignId, string sourceId, object metadata)
    {
        using var response = await Sources.Client.PatchAsJsonAsync($"/api/campaigns/{campaignId}/sources/{sourceId}", metadata);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    public async Task RemoveAsync(string campaignId, string sourceId)
    {
        using var response = await Sources.Client.DeleteAsync($"/api/campaigns/{campaignId}/sources/{sourceId}");
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    public async Task<bool> ObserveAsync(string campaignId, string sourceId) =>
        (await SendAsync(new ObservePublishedSourceCommand(Guid.Parse(campaignId), Guid.Parse(sourceId)))).Value;

    public async Task<int> ReconcileAsync() => (await SendAsync(new ReconcilePublishedSourcesCommand())).Value;

    public Task<bool> RunNextAsync() => Sources.Services.GetRequiredService<StateProposalRunner>().RunNextAsync(CancellationToken.None);

    public async Task<T> QueryAsync<T>(Func<StateDbContext, Task<T>> query)
    {
        await using var scope = Sources.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<StateDbContext>());
    }

    public ValueTask DisposeAsync() => Sources.DisposeAsync();

    private async Task<T> SendAsync<T>(IRequest<T> request)
    {
        await using var scope = Sources.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request);
    }
}
