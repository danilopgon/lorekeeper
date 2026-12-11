using System.ClientModel;
using System.ClientModel.Primitives;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OpenAI;

namespace Api.Common.Ai.Infrastructure;

/// <summary>
/// Builds the ports over the OpenAI .NET client. Its retry policy is the only retry layer: it retries timeouts,
/// network failures, <c>408</c>, <c>429</c>, <c>500</c>, <c>502</c>, <c>503</c> and <c>504</c> with growing delay; each attempt has its own timeout (`05`).
/// </summary>
public static class OpenAiCompatibleProvider
{
    /// <summary>Activity source and meter of AI calls; matched by the <c>Lorekeeper.*</c> telemetry defaults.</summary>
    public const string TelemetrySourceName = "Lorekeeper.Ai";

    // The OpenAI client refuses an empty key; Ollama accepts any value.
    private const string KeylessProviderPlaceholder = "unused";

    public static IServiceCollection AddAiProvider(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AiOptions>()
            .Bind(configuration.GetSection(AiOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton(provider => CreateEmbeddingGenerator(
            provider.GetRequiredService<IOptions<AiOptions>>().Value, provider.GetService<ILoggerFactory>()));
        services.AddSingleton(provider => CreateChatModel(
            provider.GetRequiredService<IOptions<AiOptions>>().Value, provider.GetService<ILoggerFactory>()));

        return services;
    }

    /// <param name="transport">Replaces the network in tests.</param>
    public static IEmbeddingGenerator CreateEmbeddingGenerator(
        AiOptions options, ILoggerFactory? loggerFactory = null, HttpClient? transport = null)
    {
        var client = CreateClient(options, options.EmbeddingTimeout, transport)
            .GetEmbeddingClient(options.EmbeddingModel)
            .AsIEmbeddingGenerator()
            .AsBuilder()
            .UseOpenTelemetry(loggerFactory, TelemetrySourceName, telemetry => telemetry.EnableSensitiveData = false)
            .Use(provider => new EmbeddingFailureBoundary(provider)) // inner to telemetry: it sees only error codes
            .Build();

        return new OpenAiCompatibleEmbeddingGenerator(client, options);
    }

    /// <param name="transport">Replaces the network in tests.</param>
    public static IChatModel CreateChatModel(AiOptions options, ILoggerFactory? loggerFactory = null, HttpClient? transport = null)
    {
        var client = CreateClient(options, options.ChatTimeout, transport)
            .GetChatClient(options.ChatModel)
            .AsIChatClient()
            .AsBuilder()
            .UseOpenTelemetry(loggerFactory, TelemetrySourceName, telemetry => telemetry.EnableSensitiveData = false)
            .Use(provider => new ChatFailureBoundary(provider)) // inner to telemetry: it sees only error codes
            .Build();

        return new OpenAiCompatibleChatModel(client, options);
    }

    private static OpenAIClient CreateClient(AiOptions options, TimeSpan attemptTimeout, HttpClient? transport)
    {
        var clientOptions = new OpenAIClientOptions
        {
            Endpoint = options.Endpoint,
            NetworkTimeout = attemptTimeout,
            RetryPolicy = new ClientRetryPolicy(options.MaxRetries)
        };

        if (transport is not null)
        {
            clientOptions.Transport = new HttpClientPipelineTransport(transport);
        }

        var key = string.IsNullOrWhiteSpace(options.ApiKey) ? KeylessProviderPlaceholder : options.ApiKey;
        return new OpenAIClient(new ApiKeyCredential(key), clientOptions);
    }
}
