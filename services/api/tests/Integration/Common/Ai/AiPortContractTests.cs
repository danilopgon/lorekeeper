using Api.Common.Ai;
using Api.Common.Ai.Infrastructure;
using FluentAssertions;
using Integration.Common.Ai.Fakes;

namespace Integration.Common.Ai;

public sealed class FakeAiPortContractTests : AiPortContract
{
    protected override IEmbeddingGenerator Embeddings { get; } = new FakeEmbeddingGenerator();

    protected override IChatModel Chat { get; } = new FakeChatModel();

    protected override int ExpectedDimensions => FakeEmbeddingGenerator.DefaultDimensions;

    [Fact]
    public override Task EmbedsEachTextInOrderWithFiniteVectorsOfTheConfiguredSize() =>
        base.EmbedsEachTextInOrderWithFiniteVectorsOfTheConfiguredSize();

    [Fact]
    public override Task EmbedsTheSameTextToTheSameVector() => base.EmbedsTheSameTextToTheSameVector();

    [Fact]
    public override Task AnswersInstructionsAndTurnsWithText() => base.AnswersInstructionsAndTurnsWithText();

    [Fact]
    public override Task StreamsTextDeltasAndThenCompletes() => base.StreamsTextDeltasAndThenCompletes();
}

/// <summary>The block 03 compatibility check against a local Ollama with the models in <c>appsettings.json</c>.</summary>
public sealed class OllamaAiPortContractTests : AiPortContract
{
    private static readonly AiOptions Options = OllamaFactAttribute.Options();

    protected override IEmbeddingGenerator Embeddings { get; } = OpenAiCompatibleProvider.CreateEmbeddingGenerator(Options);

    protected override IChatModel Chat { get; } = OpenAiCompatibleProvider.CreateChatModel(Options);

    protected override int ExpectedDimensions => Options.EmbeddingDimensions;

    [OllamaFact]
    public override Task EmbedsEachTextInOrderWithFiniteVectorsOfTheConfiguredSize() =>
        base.EmbedsEachTextInOrderWithFiniteVectorsOfTheConfiguredSize();

    [OllamaFact]
    public override Task EmbedsTheSameTextToTheSameVector() => base.EmbedsTheSameTextToTheSameVector();

    [OllamaFact]
    public override Task AnswersInstructionsAndTurnsWithText() => base.AnswersInstructionsAndTurnsWithText();

    [OllamaFact]
    public override Task StreamsTextDeltasAndThenCompletes() => base.StreamsTextDeltasAndThenCompletes();

    /// <summary>Streaming must honour the limit too, and report the cut as such rather than as a short answer (`05`).</summary>
    [OllamaFact]
    public async Task AStreamedReplyLongerThanTheOutputLimitIsTruncated()
    {
        var prompt = new ChatPrompt("Responde en español.", [new ChatTurn(ChatSpeaker.User, "Escribe una historia de diez párrafos sobre un barquero.")])
        {
            MaxOutputTokens = 16
        };

        var updates = new List<ChatStreamUpdate>();
        await foreach (var update in Chat.StreamAsync(prompt, CancellationToken.None))
        {
            updates.Add(update);
        }

        updates[^1].Should().Be(new ChatStreamFailed(AiErrors.Truncated));
        string.Concat(updates.OfType<ChatTextDelta>().Select(delta => delta.Text)).Length.Should().BeLessThan(200);
    }

    /// <summary>The context budget reserves the output limit (`05`), so the provider must honour it.</summary>
    [OllamaFact]
    public async Task AReplyLongerThanTheOutputLimitIsTruncated()
    {
        var prompt = new ChatPrompt("Responde en español.", [new ChatTurn(ChatSpeaker.User, "Escribe una historia de diez párrafos sobre un barquero.")])
        {
            MaxOutputTokens = 16
        };

        var result = await Chat.CompleteAsync(prompt, CancellationToken.None);

        result.Error.Should().Be(AiErrors.Truncated);
    }
}
