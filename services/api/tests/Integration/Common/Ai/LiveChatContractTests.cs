using Api.Common.Ai;
using Api.Common.Ai.Infrastructure;
using FluentAssertions;

namespace Integration.Common.Ai;

/// <summary>
/// The chat port contract for each candidate of the on-demand live-model eval, through the production adapter and the
/// chosen provider (`05`, Evaluation layers). The answer-format eval completes whole replies; Chat streams them, so a
/// model is chosen only after it streams, ends and reports a cut at the output limit here.
/// </summary>
public sealed class LiveChatContractTests
{
    private static readonly ChatPrompt Greeting = new(
        "Eres un asistente de pruebas. Responde en español con una frase corta.",
        [new ChatTurn(ChatSpeaker.User, "Di hola.")]);

    private static readonly ChatPrompt TooLong = new(
        "Responde en español.",
        [new ChatTurn(ChatSpeaker.User, "Escribe una historia de diez párrafos sobre un barquero.")])
    {
        MaxOutputTokens = 16
    };

    [LiveChatEvalFact]
    public async Task Each_candidate_streams_text_and_completes()
    {
        foreach (var (model, chat) in Candidates())
        {
            var updates = await StreamAsync(chat, Greeting);

            updates[^1].Should().BeOfType<ChatStreamCompleted>($"{model} must end its stream ({updates[^1]})");
            updates[..^1].Should().AllBeOfType<ChatTextDelta>();
            string.Concat(updates.OfType<ChatTextDelta>().Select(delta => delta.Text)).Should().NotBeNullOrWhiteSpace(model);
        }
    }

    [LiveChatEvalFact]
    public async Task Each_candidate_reports_a_streamed_reply_cut_at_the_output_limit_as_truncated()
    {
        foreach (var (model, chat) in Candidates())
        {
            var updates = await StreamAsync(chat, TooLong);

            updates[^1].Should().Be(new ChatStreamFailed(AiErrors.Truncated), model);
            string.Concat(updates.OfType<ChatTextDelta>().Select(delta => delta.Text)).Length.Should().BeLessThan(200, model);
        }
    }

    [LiveChatEvalFact]
    public async Task Each_candidate_reports_a_reply_cut_at_the_output_limit_as_truncated()
    {
        foreach (var (model, chat) in Candidates())
        {
            (await chat.CompleteAsync(TooLong, CancellationToken.None)).Error.Should().Be(AiErrors.Truncated, model);
        }
    }

    private static IEnumerable<(string Model, IChatModel Chat)> Candidates() =>
        LiveChatEvalFactAttribute.Models().Select(model =>
        {
            var options = LiveChatEvalFactAttribute.Options();
            options.ChatModel = model;
            return (model, OpenAiCompatibleProvider.CreateChatModel(options));
        });

    private static async Task<List<ChatStreamUpdate>> StreamAsync(IChatModel chat, ChatPrompt prompt)
    {
        var updates = new List<ChatStreamUpdate>();
        await foreach (var update in chat.StreamAsync(prompt, CancellationToken.None))
        {
            updates.Add(update);
        }

        updates.Should().NotBeEmpty();
        return updates;
    }
}
