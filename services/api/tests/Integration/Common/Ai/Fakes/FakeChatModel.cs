using System.Runtime.CompilerServices;
using Api.Common.Ai;
using Api.SharedKernel;

namespace Integration.Common.Ai.Fakes;

/// <summary>Replies with a fixed text, or with what the test scripted; records every prompt it receives.</summary>
public sealed class FakeChatModel(Func<ChatPrompt, Result<ChatReply>>? reply = null) : IChatModel
{
    public const string ModelName = "fake-chat";

    private readonly List<ChatPrompt> _prompts = [];

    public IReadOnlyList<ChatPrompt> Prompts => _prompts;

    public Task<Result<ChatReply>> CompleteAsync(ChatPrompt prompt, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _prompts.Add(prompt);
        return Task.FromResult(reply?.Invoke(prompt) ?? new ChatReply(ModelName, "Respuesta de prueba."));
    }

    /// <summary>The scripted stream; without one, the reply of <see cref="CompleteAsync"/> streams as a single delta.</summary>
    public Func<ChatPrompt, IReadOnlyList<ChatStreamUpdate>>? Stream { get; init; }

    public async IAsyncEnumerable<ChatStreamUpdate> StreamAsync(
        ChatPrompt prompt, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _prompts.Add(prompt);
        var updates = Stream?.Invoke(prompt) ?? AsStream(reply?.Invoke(prompt) ?? new ChatReply(ModelName, "Respuesta de prueba."));

        foreach (var update in updates)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            yield return update;
        }
    }

    private static IReadOnlyList<ChatStreamUpdate> AsStream(Result<ChatReply> reply) =>
        reply.IsSuccess
            ? [new ChatTextDelta(reply.Value!.Text), new ChatStreamCompleted(reply.Value.Model)]
            : [new ChatStreamFailed(reply.Error!)];
}
