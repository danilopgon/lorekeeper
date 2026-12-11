using Api.SharedKernel;
using Microsoft.Extensions.AI;

namespace Api.Common.Ai.Infrastructure;

/// <summary>
/// A provider failure reduced to its port error. The provider's own message can echo the prompt, and the
/// OpenTelemetry middleware records exception messages as span status, so only the error code travels outward.
/// </summary>
internal sealed class ProviderFailureException(Error error) : Exception(error.Code)
{
    public Error Error { get; } = error;
}

/// <summary>Sits between the provider and the telemetry middleware so telemetry never sees a provider exception.</summary>
internal sealed class ChatFailureBoundary(IChatClient provider) : DelegatingChatClient(provider)
{
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.GetResponseAsync(messages, options, cancellationToken);
        }
        catch (Exception exception) when (ProviderFailures.Classify(exception, cancellationToken) is { } error)
        {
            throw new ProviderFailureException(error);
        }
    }

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("IChatModel does not stream yet; block 06 decides the chat transport.");
}

/// <summary>Sits between the provider and the telemetry middleware so telemetry never sees a provider exception.</summary>
internal sealed class EmbeddingFailureBoundary(IEmbeddingGenerator<string, Embedding<float>> provider)
    : DelegatingEmbeddingGenerator<string, Embedding<float>>(provider)
{
    public override async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.GenerateAsync(values, options, cancellationToken);
        }
        catch (Exception exception) when (ProviderFailures.Classify(exception, cancellationToken) is { } error)
        {
            throw new ProviderFailureException(error);
        }
    }
}
