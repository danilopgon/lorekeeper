using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Api.Common.Ai;
using Api.Common.Ai.Infrastructure;
using FluentAssertions;

namespace Unit.Common.Ai;

public sealed class OpenAiCompatibleProviderTests
{
    private const int Dimensions = 4;

    private static AiOptions Options(int maxRetries = 2, TimeSpan? timeout = null) => new()
    {
        Endpoint = new Uri("http://ai.test/v1"),
        EmbeddingModel = "embedder",
        EmbeddingDimensions = Dimensions,
        ChatModel = "chatter",
        MaxRetries = maxRetries,
        EmbeddingTimeout = timeout ?? TimeSpan.FromSeconds(30),
        ChatTimeout = timeout ?? TimeSpan.FromSeconds(120)
    };

    [Fact]
    public async Task EmbeddingsAreReturnedInInputOrderWithTheirModelAndDimension()
    {
        var provider = new StubProvider(_ => Embeddings([1, 0, 0, 0], [0, 1, 0, 0]));
        var generator = OpenAiCompatibleProvider.CreateEmbeddingGenerator(Options(), transport: provider.Client);

        var result = await generator.GenerateAsync(["primera", "segunda"], CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Model.Should().Be("embedder");
        result.Value.Dimensions.Should().Be(Dimensions);
        result.Value.Vectors.Select(vector => vector.ToArray()).Should().BeEquivalentTo(
            [new float[] { 1, 0, 0, 0 }, [0, 1, 0, 0]], options => options.WithStrictOrdering());
    }

    [Fact]
    public async Task NoTextsNeedNoCall()
    {
        var provider = new StubProvider(_ => throw new InvalidOperationException("No call expected."));
        var generator = OpenAiCompatibleProvider.CreateEmbeddingGenerator(Options(), transport: provider.Client);

        var result = await generator.GenerateAsync([], CancellationToken.None);

        result.Value.Vectors.Should().BeEmpty();
        provider.Calls.Should().Be(0);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task TransientFailuresAreRetriedUntilTheySucceed(HttpStatusCode transient)
    {
        var provider = new StubProvider(call => call < 3 ? Status(transient) : Embeddings([1, 0, 0, 0]));
        var generator = OpenAiCompatibleProvider.CreateEmbeddingGenerator(Options(), transport: provider.Client);

        var result = await generator.GenerateAsync(["texto"], CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        provider.Calls.Should().Be(3);
    }

    [Fact]
    public async Task TransientFailuresStopAfterTheConfiguredRetries()
    {
        var provider = new StubProvider(_ => Status(HttpStatusCode.ServiceUnavailable));
        var generator = OpenAiCompatibleProvider.CreateEmbeddingGenerator(Options(maxRetries: 2), transport: provider.Client);

        var result = await generator.GenerateAsync(["texto"], CancellationToken.None);

        result.Error.Should().Be(AiErrors.Unavailable);
        provider.Calls.Should().Be(3);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task RejectionsAreNotRetried(HttpStatusCode rejection)
    {
        var provider = new StubProvider(_ => Status(rejection));
        var generator = OpenAiCompatibleProvider.CreateEmbeddingGenerator(Options(), transport: provider.Client);

        var result = await generator.GenerateAsync(["texto"], CancellationToken.None);

        result.Error.Should().Be(AiErrors.Rejected);
        provider.Calls.Should().Be(1);
    }

    [Fact]
    public async Task AnAttemptThatOutlivesItsTimeoutIsUnavailable()
    {
        var provider = new StubProvider(_ => Embeddings([1, 0, 0, 0]), delay: TimeSpan.FromSeconds(5));
        var generator = OpenAiCompatibleProvider.CreateEmbeddingGenerator(
            Options(maxRetries: 0, timeout: TimeSpan.FromMilliseconds(200)), transport: provider.Client);

        var result = await generator.GenerateAsync(["texto"], CancellationToken.None);

        result.Error.Should().Be(AiErrors.Unavailable);
    }

    [Fact]
    public async Task AnUnreachableProviderIsUnavailable()
    {
        var provider = new StubProvider(_ => throw new HttpRequestException("Connection refused."));
        var generator = OpenAiCompatibleProvider.CreateEmbeddingGenerator(Options(maxRetries: 0), transport: provider.Client);

        var result = await generator.GenerateAsync(["texto"], CancellationToken.None);

        result.Error.Should().Be(AiErrors.Unavailable);
    }

    [Fact]
    public async Task AProviderThatStaysUnreachableAfterEveryRetryIsUnavailable()
    {
        var provider = new StubProvider(_ => throw new HttpRequestException("Connection refused."));
        var generator = OpenAiCompatibleProvider.CreateEmbeddingGenerator(Options(maxRetries: 2), transport: provider.Client);

        var result = await generator.GenerateAsync(["texto"], CancellationToken.None);

        result.Error.Should().Be(AiErrors.Unavailable);
        provider.Calls.Should().Be(3);
    }

    [Fact]
    public async Task EveryAttemptTimingOutIsUnavailable()
    {
        var provider = new StubProvider(_ => ChatCompletion("Tarde."), delay: TimeSpan.FromSeconds(5));
        var chat = OpenAiCompatibleProvider.CreateChatModel(
            Options(maxRetries: 2, timeout: TimeSpan.FromMilliseconds(200)), transport: provider.Client);

        var result = await chat.CompleteAsync(new ChatPrompt("Instrucciones.", [new ChatTurn(ChatSpeaker.User, "Hola")]), CancellationToken.None);

        result.Error.Should().Be(AiErrors.Unavailable);
        provider.Calls.Should().Be(3);
    }

    [Fact]
    public async Task ADisposedTransportIsAFaultNotAnInvalidResponse()
    {
        var provider = new StubProvider(_ => throw new ObjectDisposedException("transport"));
        var generator = OpenAiCompatibleProvider.CreateEmbeddingGenerator(Options(maxRetries: 0), transport: provider.Client);

        var call = () => generator.GenerateAsync(["texto"], CancellationToken.None);

        await call.Should().ThrowAsync<ObjectDisposedException>();
    }

    [Fact]
    public async Task TheCallersCancellationPropagates()
    {
        var provider = new StubProvider(_ => Embeddings([1, 0, 0, 0]), delay: TimeSpan.FromSeconds(5));
        var generator = OpenAiCompatibleProvider.CreateEmbeddingGenerator(Options(), transport: provider.Client);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var call = () => generator.GenerateAsync(["texto"], cancellation.Token);

        await call.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task VectorsOfAnotherDimensionAreAnInvalidResponse()
    {
        var provider = new StubProvider(_ => Embeddings([1, 0, 0]));
        var generator = OpenAiCompatibleProvider.CreateEmbeddingGenerator(Options(), transport: provider.Client);

        var result = await generator.GenerateAsync(["texto"], CancellationToken.None);

        result.Error.Should().Be(AiErrors.InvalidResponse);
    }

    [Fact]
    public async Task FewerVectorsThanTextsAreAnInvalidResponse()
    {
        var provider = new StubProvider(_ => Embeddings([1, 0, 0, 0]));
        var generator = OpenAiCompatibleProvider.CreateEmbeddingGenerator(Options(), transport: provider.Client);

        var result = await generator.GenerateAsync(["uno", "dos"], CancellationToken.None);

        result.Error.Should().Be(AiErrors.InvalidResponse);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"data":[{"embedding":"not a vector"}]}""")]
    public async Task AMalformedEmbeddingResponseIsAnInvalidResponse(string body)
    {
        var provider = new StubProvider(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = Json(body) });
        var generator = OpenAiCompatibleProvider.CreateEmbeddingGenerator(Options(), transport: provider.Client);

        var result = await generator.GenerateAsync(["texto"], CancellationToken.None);

        result.Error.Should().Be(AiErrors.InvalidResponse);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"choices":"not a list"}""")]
    public async Task AMalformedChatResponseIsAnInvalidResponse(string body)
    {
        var provider = new StubProvider(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = Json(body) });
        var chat = OpenAiCompatibleProvider.CreateChatModel(Options(), transport: provider.Client);

        var result = await chat.CompleteAsync(new ChatPrompt("Instrucciones.", [new ChatTurn(ChatSpeaker.User, "Hola")]), CancellationToken.None);

        result.Error.Should().Be(AiErrors.InvalidResponse);
    }

    [Fact]
    public async Task ChatSendsInstructionsBeforeTheTurnsAndReturnsTheReply()
    {
        var provider = new StubProvider(_ => ChatCompletion("Respuesta."));
        var chat = OpenAiCompatibleProvider.CreateChatModel(Options(), transport: provider.Client);
        var prompt = new ChatPrompt("Responde solo con la evidencia.",
            [new ChatTurn(ChatSpeaker.User, "¿Quién?"), new ChatTurn(ChatSpeaker.Assistant, "Nadie."), new ChatTurn(ChatSpeaker.User, "¿Seguro?")]);

        var result = await chat.CompleteAsync(prompt, CancellationToken.None);

        result.Value.Should().Be(new ChatReply("chatter", "Respuesta."));
        using var request = JsonDocument.Parse(provider.LastRequestBody!);
        request.RootElement.GetProperty("model").GetString().Should().Be("chatter");
        request.RootElement.GetProperty("messages").EnumerateArray()
            .Select(message => message.GetProperty("role").GetString())
            .Should().Equal("system", "user", "assistant", "user");
    }

    [Fact]
    public async Task ChatTurnsReasoningOffAndSendsTheOutputLimit()
    {
        var provider = new StubProvider(_ => ChatCompletion("Respuesta."));
        var chat = OpenAiCompatibleProvider.CreateChatModel(Options(), transport: provider.Client);

        await chat.CompleteAsync(
            new ChatPrompt("Instrucciones.", [new ChatTurn(ChatSpeaker.User, "Hola")]) { MaxOutputTokens = 512 },
            CancellationToken.None);

        using var request = JsonDocument.Parse(provider.LastRequestBody!);
        request.RootElement.GetProperty("reasoning_effort").GetString().Should().Be("none");
        // Ollama 0.40 ignores max_completion_tokens, so the limit must go as max_tokens (`05`).
        request.RootElement.TryGetProperty("max_completion_tokens", out _).Should().BeFalse();
        var limit = request.RootElement.GetProperty("max_tokens");
        limit.GetInt32().Should().Be(512);
    }

    [Fact]
    public async Task AReplyCutAtTheOutputLimitIsTruncatedNotAnAnswer()
    {
        var provider = new StubProvider(_ => ChatCompletion("Tomás está", finishReason: "length"));
        var chat = OpenAiCompatibleProvider.CreateChatModel(Options(), transport: provider.Client);

        var result = await chat.CompleteAsync(new ChatPrompt("Instrucciones.", [new ChatTurn(ChatSpeaker.User, "Hola")]), CancellationToken.None);

        result.Error.Should().Be(AiErrors.Truncated);
    }

    [Fact]
    public async Task AnEmptyChatReplyIsAnInvalidResponse()
    {
        var provider = new StubProvider(_ => ChatCompletion(""));
        var chat = OpenAiCompatibleProvider.CreateChatModel(Options(), transport: provider.Client);

        var result = await chat.CompleteAsync(new ChatPrompt("Instrucciones.", [new ChatTurn(ChatSpeaker.User, "Hola")]), CancellationToken.None);

        result.Error.Should().Be(AiErrors.InvalidResponse);
    }

    [Fact]
    public async Task ChatFailuresAreRetriedLikeEmbeddings()
    {
        var provider = new StubProvider(call => call == 1 ? Status(HttpStatusCode.BadGateway) : ChatCompletion("Hola."));
        var chat = OpenAiCompatibleProvider.CreateChatModel(Options(), transport: provider.Client);

        var result = await chat.CompleteAsync(new ChatPrompt("Instrucciones.", [new ChatTurn(ChatSpeaker.User, "Hola")]), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        provider.Calls.Should().Be(2);
    }

    [Fact]
    public async Task ChatCallsAreTracedWithTheModelButNeverTheText()
    {
        var activities = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == OpenAiCompatibleProvider.TelemetrySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activities.Add
        };
        ActivitySource.AddActivityListener(listener);
        var provider = new StubProvider(_ => ChatCompletion("Mirela cobra tres monedas."));
        var chat = OpenAiCompatibleProvider.CreateChatModel(Options(), transport: provider.Client);

        await chat.CompleteAsync(new ChatPrompt("Instrucciones secretas.", [new ChatTurn(ChatSpeaker.User, "¿Cuánto cobra Mirela?")]), CancellationToken.None);

        var span = activities.Should().ContainSingle().Subject;
        span.GetTagItem("gen_ai.request.model").Should().Be("chatter");
        var recorded = string.Join("\n", span.TagObjects.Select(tag => $"{tag.Key}={tag.Value}")
            .Concat(span.Events.SelectMany(spanEvent => spanEvent.Tags.Select(tag => $"{tag.Key}={tag.Value}"))));
        recorded.Should().NotContain("Mirela").And.NotContain("secretas");
    }

    [Fact]
    public async Task AProviderErrorThatEchoesThePromptNeverReachesTheSpan()
    {
        var activities = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == OpenAiCompatibleProvider.TelemetrySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activities.Add
        };
        ActivitySource.AddActivityListener(listener);
        var provider = new StubProvider(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = Json("""{"error":{"message":"Prompt too long: ¿Cuánto cobra Mirela?"}}""")
        });
        var chat = OpenAiCompatibleProvider.CreateChatModel(Options(), transport: provider.Client);

        var result = await chat.CompleteAsync(new ChatPrompt("Instrucciones.", [new ChatTurn(ChatSpeaker.User, "¿Cuánto cobra Mirela?")]), CancellationToken.None);

        result.Error.Should().Be(AiErrors.Rejected);
        var span = activities.Should().ContainSingle().Subject;
        span.Status.Should().Be(ActivityStatusCode.Error);
        var recorded = string.Join("\n", new[] { span.StatusDescription ?? "" }
            .Concat(span.TagObjects.Select(tag => $"{tag.Key}={tag.Value}"))
            .Concat(span.Events.SelectMany(spanEvent => spanEvent.Tags.Select(tag => $"{tag.Key}={tag.Value}"))));
        recorded.Should().NotContain("Mirela");
    }

    [Fact]
    public async Task AnEmbeddingErrorThatEchoesTheTextNeverReachesTheSpan()
    {
        var activities = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == OpenAiCompatibleProvider.TelemetrySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activities.Add
        };
        ActivitySource.AddActivityListener(listener);
        var provider = new StubProvider(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = Json("""{"error":{"message":"Input too long: La torre de Mirela"}}""")
        });
        var generator = OpenAiCompatibleProvider.CreateEmbeddingGenerator(Options(), transport: provider.Client);

        var result = await generator.GenerateAsync(["La torre de Mirela"], CancellationToken.None);

        result.Error.Should().Be(AiErrors.Rejected);
        var span = activities.Should().ContainSingle().Subject;
        var recorded = string.Join("\n", new[] { span.StatusDescription ?? "" }
            .Concat(span.TagObjects.Select(tag => $"{tag.Key}={tag.Value}"))
            .Concat(span.Events.SelectMany(spanEvent => spanEvent.Tags.Select(tag => $"{tag.Key}={tag.Value}"))));
        recorded.Should().NotContain("Mirela");
    }

    private static HttpResponseMessage Status(HttpStatusCode status)
    {
        var response = new HttpResponseMessage(status) { Content = Json("""{"error":{"message":"stub"}}""") };
        response.Headers.Add("Retry-After", "0");
        return response;
    }

    private static HttpResponseMessage Embeddings(params float[][] vectors) => new(HttpStatusCode.OK)
    {
        Content = Json(JsonSerializer.Serialize(new
        {
            @object = "list",
            model = "embedder",
            data = vectors.Select((vector, index) => new { @object = "embedding", index, embedding = vector }),
            usage = new { prompt_tokens = 1, total_tokens = 1 }
        }))
    };

    private static HttpResponseMessage ChatCompletion(string content, string finishReason = "stop") => new(HttpStatusCode.OK)
    {
        Content = Json(JsonSerializer.Serialize(new
        {
            id = "chatcmpl-stub",
            @object = "chat.completion",
            created = 0,
            model = "chatter",
            choices = new[] { new { index = 0, finish_reason = finishReason, message = new { role = "assistant", content } } },
            usage = new { prompt_tokens = 1, completion_tokens = 1, total_tokens = 2 }
        }))
    };

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private sealed class StubProvider(Func<int, HttpResponseMessage> respond, TimeSpan? delay = null) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        public string? LastRequestBody { get; private set; }

        public HttpClient Client => new(this) { Timeout = Timeout.InfiniteTimeSpan };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            LastRequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            if (delay is { } wait)
            {
                await Task.Delay(wait, cancellationToken);
            }

            return respond(Calls);
        }
    }
}
