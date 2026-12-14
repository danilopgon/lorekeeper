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

    [Fact]
    public async Task AStreamedReplyArrivesAsDeltasThenCompletesWithItsModel()
    {
        var provider = new StubProvider(_ => ChatStream(["Mirela ", "capitanea ", "la Gaviota [F1]."]));
        var chat = OpenAiCompatibleProvider.CreateChatModel(Options(), transport: provider.Client);

        var updates = await StreamAsync(chat);

        updates.Should().Equal(
            new ChatTextDelta("Mirela "),
            new ChatTextDelta("capitanea "),
            new ChatTextDelta("la Gaviota [F1]."),
            new ChatStreamCompleted("chatter"));
    }

    [Fact]
    public async Task AStreamedRequestTurnsReasoningOffAndSendsTheOutputLimit()
    {
        var provider = new StubProvider(_ => ChatStream(["Respuesta."]));
        var chat = OpenAiCompatibleProvider.CreateChatModel(Options(), transport: provider.Client);

        await StreamAsync(chat, maxOutputTokens: 512);

        using var request = JsonDocument.Parse(provider.LastRequestBody!);
        request.RootElement.GetProperty("stream").GetBoolean().Should().BeTrue();
        request.RootElement.GetProperty("reasoning_effort").GetString().Should().Be("none");
        request.RootElement.TryGetProperty("max_completion_tokens", out _).Should().BeFalse();
        request.RootElement.GetProperty("max_tokens").GetInt32().Should().Be(512);
    }

    [Fact]
    public async Task AStreamCutAtTheOutputLimitFailsAsTruncatedAfterItsText()
    {
        var provider = new StubProvider(_ => ChatStream(["Tomás ", "está"], finishReason: "length"));
        var chat = OpenAiCompatibleProvider.CreateChatModel(Options(), transport: provider.Client);

        var updates = await StreamAsync(chat);

        updates.Should().Equal(new ChatTextDelta("Tomás "), new ChatTextDelta("está"), new ChatStreamFailed(AiErrors.Truncated));
    }

    [Fact]
    public async Task AStreamThatSpentTheWholeOutputLimitIsTruncatedEvenWhenItSaysStop()
    {
        // Workers AI streams a cut reply this way: finish_reason stop, with usage at the limit.
        var provider = new StubProvider(_ => ChatStream(["Tomás ", "está"], completionTokens: 16));
        var chat = OpenAiCompatibleProvider.CreateChatModel(Options(), transport: provider.Client);

        var updates = await StreamAsync(chat, maxOutputTokens: 16);

        updates.Should().Equal(new ChatTextDelta("Tomás "), new ChatTextDelta("está"), new ChatStreamFailed(AiErrors.Truncated));
    }

    [Fact]
    public async Task AStreamThatEndsUnderTheOutputLimitCompletes()
    {
        var provider = new StubProvider(_ => ChatStream(["Tomás vive [F1]."], completionTokens: 15));
        var chat = OpenAiCompatibleProvider.CreateChatModel(Options(), transport: provider.Client);

        (await StreamAsync(chat, maxOutputTokens: 16))[^1].Should().Be(new ChatStreamCompleted("chatter"));
    }

    [Fact]
    public async Task AStreamWithNoTextIsAnInvalidResponse()
    {
        var provider = new StubProvider(_ => ChatStream([]));
        var chat = OpenAiCompatibleProvider.CreateChatModel(Options(), transport: provider.Client);

        (await StreamAsync(chat)).Should().Equal(new ChatStreamFailed(AiErrors.InvalidResponse));
    }

    [Fact]
    public async Task AStreamOfWhitespaceAloneIsAnInvalidResponse()
    {
        var provider = new StubProvider(_ => ChatStream([" ", "\n"]));
        var chat = OpenAiCompatibleProvider.CreateChatModel(Options(), transport: provider.Client);

        (await StreamAsync(chat))[^1].Should().Be(new ChatStreamFailed(AiErrors.InvalidResponse));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "ai_provider_rejected")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "ai_provider_unavailable")]
    public async Task AStreamRefusedBeforeAnyTextFailsWithTheProviderError(HttpStatusCode status, string code)
    {
        var provider = new StubProvider(_ => Status(status));
        var chat = OpenAiCompatibleProvider.CreateChatModel(Options(maxRetries: 1), transport: provider.Client);

        var updates = await StreamAsync(chat);

        updates.Should().ContainSingle().Which.Should().BeOfType<ChatStreamFailed>().Which.Error.Code.Should().Be(code);
    }

    [Fact]
    public async Task AStreamThatBreaksAfterSomeTextFailsAsUnavailable()
    {
        var provider = new StubProvider(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new BrokenStream(Encoding.UTF8.GetBytes(StreamChunk("Mirela ", null))))
            {
                Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/event-stream") }
            }
        });
        var chat = OpenAiCompatibleProvider.CreateChatModel(Options(), transport: provider.Client);

        var updates = await StreamAsync(chat);

        updates.Should().Equal(new ChatTextDelta("Mirela "), new ChatStreamFailed(AiErrors.Unavailable));
    }

    [Fact]
    public async Task AMalformedStreamChunkIsAnInvalidResponse()
    {
        var provider = new StubProvider(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(StreamChunk("Mirela ", null) + "data: {not json}\n\n", Encoding.UTF8, "text/event-stream")
        });
        var chat = OpenAiCompatibleProvider.CreateChatModel(Options(), transport: provider.Client);

        var updates = await StreamAsync(chat);

        updates.Should().Equal(new ChatTextDelta("Mirela "), new ChatStreamFailed(AiErrors.InvalidResponse));
    }

    [Fact]
    public async Task TheCallersCancellationStopsTheStream()
    {
        var provider = new StubProvider(_ => ChatStream(["Respuesta."]), delay: TimeSpan.FromSeconds(5));
        var chat = OpenAiCompatibleProvider.CreateChatModel(Options(), transport: provider.Client);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        var reading = () => StreamAsync(chat, cancellationToken: cancellation.Token);

        await reading.Should().ThrowAsync<OperationCanceledException>();
    }

    private static async Task<List<ChatStreamUpdate>> StreamAsync(
        IChatModel chat, int? maxOutputTokens = null, CancellationToken cancellationToken = default)
    {
        var prompt = new ChatPrompt("Instrucciones.", [new ChatTurn(ChatSpeaker.User, "Hola")]) { MaxOutputTokens = maxOutputTokens };
        var updates = new List<ChatStreamUpdate>();
        await foreach (var update in chat.StreamAsync(prompt, cancellationToken))
        {
            updates.Add(update);
        }

        return updates;
    }

    private static HttpResponseMessage ChatStream(string[] deltas, string finishReason = "stop", int? completionTokens = null)
    {
        var body = new StringBuilder();
        foreach (var delta in deltas)
        {
            body.Append(StreamChunk(delta, null));
        }

        body.Append(StreamChunk(null, finishReason));
        if (completionTokens is { } tokens)
        {
            body.Append(UsageChunk(tokens));
        }

        body.Append("data: [DONE]\n\n");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body.ToString(), Encoding.UTF8, "text/event-stream") };
    }

    private static string StreamChunk(string? content, string? finishReason) =>
        "data: " + JsonSerializer.Serialize(new
        {
            id = "chatcmpl-stub",
            @object = "chat.completion.chunk",
            created = 0,
            model = "chatter",
            choices = new[] { new { index = 0, delta = new { content }, finish_reason = finishReason } }
        }) + "\n\n";

    private static string UsageChunk(int completionTokens) =>
        "data: " + JsonSerializer.Serialize(new
        {
            id = "chatcmpl-stub",
            @object = "chat.completion.chunk",
            created = 0,
            model = "chatter",
            choices = Array.Empty<object>(),
            usage = new { prompt_tokens = 10, completion_tokens = completionTokens, total_tokens = 10 + completionTokens }
        }) + "\n\n";

    /// <summary>Serves its bytes, then fails like a connection that drops in the middle of a stream.</summary>
    private sealed class BrokenStream(byte[] bytes) : Stream
    {
        private int _position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_position == bytes.Length)
            {
                throw new IOException("Connection reset.");
            }

            var read = Math.Min(count, bytes.Length - _position);
            Array.Copy(bytes, _position, buffer, offset, read);
            _position += read;
            return read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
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
