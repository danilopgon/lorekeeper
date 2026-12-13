using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Api.Common.Ai;
using Api.Modules.Chat.Application;
using Api.Modules.Chat.Infrastructure.Turns;
using Api.SharedKernel;
using FluentAssertions;
using Integration.Common.Ai.Fakes;
using Integration.Modules.Sources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Integration.Modules.Chat;

/// <summary>The API with PostgreSQL, the ingestion worker, a scripted chat model and an embedding provider that can fail.</summary>
internal sealed class ChatApi : IAsyncDisposable
{
    private ChatApi(SourcesApi sources, ScriptedChatModel chat, SwitchableEmbeddingGenerator embeddings)
    {
        Sources = sources;
        Chat = chat;
        Embeddings = embeddings;
    }

    public SourcesApi Sources { get; }

    public ScriptedChatModel Chat { get; }

    public SwitchableEmbeddingGenerator Embeddings { get; }

    public HttpClient Client => Sources.Client;

    public static async Task<ChatApi> StartAsync(TimeSpan? turnTimeout = null)
    {
        var chat = new ScriptedChatModel();
        var embeddings = new SwitchableEmbeddingGenerator();
        var sources = await SourcesApi.StartAsync(configureServices: services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IEmbeddingGenerator>(embeddings));
            services.Replace(ServiceDescriptor.Singleton<IChatModel>(chat));
            services.Configure<ChatOptions>(options =>
            {
                options.PingInterval = TimeSpan.FromMilliseconds(100);
                options.TurnTimeout = turnTimeout ?? TimeSpan.FromSeconds(30);
            });
        });

        return new ChatApi(sources, chat, embeddings);
    }

    public Task<string> CreateCampaignAsync(string name) => Sources.CreateCampaignAsync(name);

    /// <summary>Pastes a note and waits until it is published and embedded, so both retrieval lists find it.</summary>
    public async Task<string> PublishAsync(string campaignId, string title, string text)
    {
        var source = await Sources.PasteAsync(campaignId, title, text);
        var sourceId = source["id"]!.GetValue<string>();
        await Sources.WaitForSourceAsync(campaignId, sourceId, candidate =>
            candidate["availability"]!.GetValue<string>() == "available"
            && candidate["semanticIndex"]?["state"]?.GetValue<string>() == "ready");
        return sourceId;
    }

    public async Task<string> CreateThreadAsync(string campaignId)
    {
        using var response = await Client.PostAsync($"/api/campaigns/{campaignId}/chat/threads", null);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<string>();
    }

    public async Task<JsonObject> GetThreadAsync(string campaignId, string threadId) =>
        (await Client.GetFromJsonAsync<JsonObject>($"/api/campaigns/{campaignId}/chat/threads/{threadId}"))!;

    public Task<TurnStream> AskAsync(string campaignId, string threadId, object? body) =>
        TurnStream.OpenAsync(Client, $"/api/campaigns/{campaignId}/chat/threads/{threadId}/turns", JsonContent.Create(body));

    public Task<TurnStream> AskAsync(string campaignId, string threadId, string question) =>
        AskAsync(campaignId, threadId, new { question });

    public Task<TurnStream> RetryAsync(string campaignId, string threadId, string turnId) =>
        TurnStream.OpenAsync(Client, $"/api/campaigns/{campaignId}/chat/threads/{threadId}/turns/{turnId}/retry", null);

    /// <summary>Asks and reads the whole stream.</summary>
    public async Task<IReadOnlyList<SseEvent>> AskToEndAsync(string campaignId, string threadId, string question)
    {
        await using var stream = await AskAsync(campaignId, threadId, question);
        stream.StatusCode.Should().Be(HttpStatusCode.OK);
        return await stream.ReadToEndAsync();
    }

    /// <summary>Waits until every turn the runner started has finished.</summary>
    public async Task WaitForRunnerAsync()
    {
        var runner = Sources.Services.GetRequiredService<ChatTurnRunner>();
        await Task.WhenAll(runner.Running).WaitAsync(TimeSpan.FromSeconds(15));
    }

    public async Task<JsonObject> WaitForTurnAsync(string campaignId, string threadId, Func<JsonObject, bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        while (true)
        {
            var thread = await GetThreadAsync(campaignId, threadId);
            var turn = thread["turns"]!.AsArray().Last()!.AsObject();
            if (condition(turn))
            {
                return turn;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"The turn never reached the expected state; last seen: {turn.ToJsonString()}");
            }

            await Task.Delay(50);
        }
    }

    public async ValueTask DisposeAsync() => await Sources.DisposeAsync();
}

internal sealed record SseEvent(string Name, JsonObject Data);

/// <summary>A POST answered with <c>text/event-stream</c>, or with Problem Details before the stream starts.</summary>
internal sealed class TurnStream : IAsyncDisposable
{
    private static readonly HashSet<string> Final = ["turn-completed", "turn-failed"];

    private readonly HttpResponseMessage _response;
    private StreamReader? _reader;

    private TurnStream(HttpResponseMessage response) => _response = response;

    public HttpStatusCode StatusCode => _response.StatusCode;

    public HttpResponseMessage Response => _response;

    public static async Task<TurnStream> OpenAsync(HttpClient client, string url, HttpContent? content)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = content };
        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        return new TurnStream(response);
    }

    public async Task<JsonObject> ProblemAsync() => (await _response.Content.ReadFromJsonAsync<JsonObject>())!;

    public async Task<SseEvent> ReadAsync()
    {
        _response.Content.Headers.ContentType!.MediaType.Should().Be("text/event-stream");
        _reader ??= new StreamReader(await _response.Content.ReadAsStreamAsync());
        string? name = null;
        string? data = null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (await _reader.ReadLineAsync(timeout.Token) is { } line)
        {
            if (line.Length == 0)
            {
                if (name is not null && data is not null)
                {
                    return new SseEvent(name, JsonNode.Parse(data)!.AsObject());
                }

                continue;
            }

            if (line.StartsWith("event: ", StringComparison.Ordinal))
            {
                name = line["event: ".Length..];
            }
            else if (line.StartsWith("data: ", StringComparison.Ordinal))
            {
                data = line["data: ".Length..];
            }
        }

        throw new EndOfStreamException("The event stream ended without a final event.");
    }

    /// <summary>Reads up to the final event and checks that the stream then ends.</summary>
    public async Task<IReadOnlyList<SseEvent>> ReadToEndAsync()
    {
        var events = new List<SseEvent>();
        while (true)
        {
            var next = await ReadAsync();
            events.Add(next);
            if (Final.Contains(next.Name))
            {
                (await _reader!.ReadToEndAsync()).Should().NotContain("event:", "exactly one final event ends the stream");
                return events;
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        _reader?.Dispose();
        _response.Dispose();
        return ValueTask.CompletedTask;
    }
}

/// <summary>A chat model whose stream each test scripts; it records every prompt.</summary>
internal sealed class ScriptedChatModel : IChatModel
{
    private readonly ConcurrentQueue<ChatPrompt> _prompts = new();

    public IReadOnlyList<ChatPrompt> Prompts => [.. _prompts];

    public Func<ChatPrompt, CancellationToken, IAsyncEnumerable<ChatStreamUpdate>> Script { get; set; } = Reply("Respuesta [F1].");

    public Task<Result<ChatReply>> CompleteAsync(ChatPrompt prompt, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Chat answers stream.");

    public async IAsyncEnumerable<ChatStreamUpdate> StreamAsync(ChatPrompt prompt, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        _prompts.Enqueue(prompt);
        await foreach (var update in Script(prompt, cancellationToken).WithCancellation(cancellationToken))
        {
            yield return update;
        }
    }

    public static Func<ChatPrompt, CancellationToken, IAsyncEnumerable<ChatStreamUpdate>> Reply(params string[] deltas) =>
        (_, cancellationToken) => Updates(deltas, null, null, cancellationToken);

    public static Func<ChatPrompt, CancellationToken, IAsyncEnumerable<ChatStreamUpdate>> Fails(Error error) =>
        (_, cancellationToken) => Updates([], null, error, cancellationToken);

    /// <summary>Streams the first delta, then waits for <paramref name="gate"/> before the rest.</summary>
    public static Func<ChatPrompt, CancellationToken, IAsyncEnumerable<ChatStreamUpdate>> Gated(Task gate, params string[] deltas) =>
        (_, cancellationToken) => Updates(deltas, gate, null, cancellationToken);

    private static async IAsyncEnumerable<ChatStreamUpdate> Updates(
        string[] deltas, Task? gate, Error? failure, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        for (var index = 0; index < deltas.Length; index++)
        {
            await Task.Yield();
            if (index == 1 && gate is not null)
            {
                await gate.WaitAsync(cancellationToken);
            }

            yield return new ChatTextDelta(deltas[index]);
        }

        if (gate is not null && deltas.Length <= 1)
        {
            await gate.WaitAsync(cancellationToken);
        }

        yield return failure is null ? new ChatStreamCompleted(FakeChatModel.ModelName) : new ChatStreamFailed(failure);
    }
}

internal sealed class SwitchableEmbeddingGenerator : IEmbeddingGenerator
{
    private readonly FakeEmbeddingGenerator _fake = new();

    public Error? Failure { get; set; }

    public Task<Result<Embeddings>> GenerateAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken) =>
        Failure is { } failure ? Task.FromResult<Result<Embeddings>>(failure) : _fake.GenerateAsync(texts, cancellationToken);
}
