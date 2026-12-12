using Api.Common.Ai;
using FluentAssertions;

namespace Integration.Common.Ai;

/// <summary>
/// What every implementation of the AI ports must do. The fakes run it always; the Ollama adapter runs it when
/// <see cref="OllamaFactAttribute.EndpointVariable"/> points at a running Ollama (`05`, block 03 compatibility check).
/// </summary>
public abstract class AiPortContract
{
    protected abstract IEmbeddingGenerator Embeddings { get; }

    protected abstract IChatModel Chat { get; }

    protected abstract int ExpectedDimensions { get; }

    public virtual async Task EmbedsEachTextInOrderWithFiniteVectorsOfTheConfiguredSize()
    {
        string[] texts = ["La torre del hechicero arde en la sesión 3.", "Mirela vende pociones en Puerto Ceniza."];

        var result = await Embeddings.GenerateAsync(texts, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Dimensions.Should().Be(ExpectedDimensions);
        result.Value.Model.Should().NotBeNullOrWhiteSpace();
        result.Value.Vectors.Should().HaveCount(texts.Length)
            .And.AllSatisfy(vector => vector.Length.Should().Be(ExpectedDimensions));
        result.Value.Vectors.SelectMany(vector => vector.ToArray()).Should().OnlyContain(value => float.IsFinite(value));
        Cosine(result.Value.Vectors[0], result.Value.Vectors[1]).Should().BeLessThan(0.999, "different texts are not the same vector");
    }

    public virtual async Task EmbedsTheSameTextToTheSameVector()
    {
        var first = await Embeddings.GenerateAsync(["El dragón duerme bajo la montaña."], CancellationToken.None);
        var second = await Embeddings.GenerateAsync(["El dragón duerme bajo la montaña."], CancellationToken.None);

        Cosine(first.Value.Vectors[0], second.Value.Vectors[0]).Should().BeGreaterThan(0.999);
    }

    public virtual async Task AnswersInstructionsAndTurnsWithText()
    {
        var prompt = new ChatPrompt(
            "Eres un asistente de pruebas. Responde en español con una frase corta.",
            [new ChatTurn(ChatSpeaker.User, "Di hola.")]);

        var result = await Chat.CompleteAsync(prompt, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value.Text.Should().NotBeNullOrWhiteSpace();
        result.Value.Model.Should().NotBeNullOrWhiteSpace();
    }

    public virtual async Task StreamsTextDeltasAndThenCompletes()
    {
        var prompt = new ChatPrompt(
            "Eres un asistente de pruebas. Responde en español con una frase corta.",
            [new ChatTurn(ChatSpeaker.User, "Di hola.")]);

        var updates = new List<ChatStreamUpdate>();
        await foreach (var update in Chat.StreamAsync(prompt, CancellationToken.None))
        {
            updates.Add(update);
        }

        updates.Should().NotBeEmpty();
        updates[^1].Should().BeOfType<ChatStreamCompleted>().Which.Model.Should().NotBeNullOrWhiteSpace();
        updates[..^1].Should().AllBeOfType<ChatTextDelta>();
        string.Concat(updates.OfType<ChatTextDelta>().Select(delta => delta.Text)).Should().NotBeNullOrWhiteSpace();
    }

    protected static double Cosine(ReadOnlyMemory<float> left, ReadOnlyMemory<float> right)
    {
        double dot = 0, leftNorm = 0, rightNorm = 0;
        for (var index = 0; index < left.Length; index++)
        {
            dot += left.Span[index] * right.Span[index];
            leftNorm += left.Span[index] * left.Span[index];
            rightNorm += right.Span[index] * right.Span[index];
        }

        return dot / Math.Sqrt(leftNorm * rightNorm);
    }
}
