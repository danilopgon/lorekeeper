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
}
