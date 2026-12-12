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
