using Api.Common.Ai;
using Integration.Evals;

namespace Integration.Common.Ai;

/// <summary>
/// The on-demand live-model eval (`05`, Evaluation layers): runs only when <see cref="ModelsVariable"/> names the chat
/// models to compare and the provider in <see cref="ProviderVariable"/> is reachable. <c>ollama</c> (the default) needs
/// <see cref="OllamaFactAttribute.EndpointVariable"/>; <c>workers-ai</c> needs the Workers AI user secrets (`09`). CI sets
/// neither, so there the eval reports as skipped, never as passed.
/// </summary>
public sealed class LiveChatEvalFactAttribute : FactAttribute
{
    public const string ModelsVariable = "LOREKEEPER_EVAL_CHAT_MODELS";
    public const string ProviderVariable = "LOREKEEPER_EVAL_PROVIDER";
    public const string RunsVariable = "LOREKEEPER_EVAL_RUNS";
    public const string Ollama = "ollama";
    public const string WorkersAi = "workers-ai";

    public LiveChatEvalFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ModelsVariable)))
        {
            Skip = $"Set {ModelsVariable} to the chat models to evaluate (comma-separated).";
        }
        else if (Runs() is null)
        {
            Skip = $"{RunsVariable} must be a whole number from 1 to 10.";
        }
        else if (Provider() == WorkersAi)
        {
            if (!WorkersAiFactAttribute.HasSecrets())
            {
                Skip = $"Store WorkersAi:ApiToken and WorkersAi:AccountId as user secrets with id {WorkersAiFactAttribute.UserSecretsId} (docs/09-delivery.md).";
            }
        }
        else if (Provider() != Ollama)
        {
            Skip = $"{ProviderVariable} must be {Ollama} or {WorkersAi}.";
        }
        else if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(OllamaFactAttribute.EndpointVariable)))
        {
            Skip = $"Set {OllamaFactAttribute.EndpointVariable} to run against a local Ollama.";
        }
    }

    /// <summary>The chat models named in <see cref="ModelsVariable"/>.</summary>
    public static string[] Models() =>
        (Environment.GetEnvironmentVariable(ModelsVariable) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static string Provider() =>
        Environment.GetEnvironmentVariable(ProviderVariable) is { Length: > 0 } provider ? provider.Trim().ToLowerInvariant() : Ollama;

    /// <summary>
    /// How many times each case is answered per model: 1 when <see cref="RunsVariable"/> is unset, null when it is not
    /// a whole number from 1 to 10, so a requested repeat count is never quietly ignored.
    /// </summary>
    public static int? Runs() =>
        Environment.GetEnvironmentVariable(RunsVariable) is not { Length: > 0 } value ? 1
        : int.TryParse(value, out var runs) && runs is >= 1 and <= 10 ? runs
        : null;

    /// <summary>The API's AI settings pointed at the chosen provider.</summary>
    public static AiOptions Options() => Provider() == WorkersAi ? WorkersAiFactAttribute.Options() : OllamaFactAttribute.Options();
}
