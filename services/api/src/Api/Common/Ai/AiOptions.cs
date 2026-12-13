using System.ComponentModel.DataAnnotations;

namespace Api.Common.Ai;

/// <summary>
/// The OpenAI-compatible provider (`05`, `09`): locally Ollama, in production Cloudflare Workers AI (ADR-013).
/// Validated for shape at startup; the provider itself is never contacted until a call needs it.
/// </summary>
public sealed class AiOptions : IValidatableObject
{
    public const string SectionName = "Ai";

    /// <summary>Base URL of the OpenAI-compatible API, ending in <c>/v1</c>.</summary>
    [Required]
    public Uri? Endpoint { get; set; }

    /// <summary>Optional; Ollama ignores it. Never committed.</summary>
    public string? ApiKey { get; set; }

    [Required(AllowEmptyStrings = false)]
    public string EmbeddingModel { get; set; } = "";

    /// <summary>Every embedding model must produce vectors of this size; anything else is an invalid response.</summary>
    [Range(1, 8192)]
    public int EmbeddingDimensions { get; set; }

    [Required(AllowEmptyStrings = false)]
    public string ChatModel { get; set; } = "";

    public TimeSpan EmbeddingTimeout { get; set; } = TimeSpan.FromSeconds(30);

    public TimeSpan ChatTimeout { get; set; } = TimeSpan.FromSeconds(120);

    /// <summary>
    /// The chat model's context window in tokens; the answer prompt is packed to fit it (`05`, Grounded answers). At
    /// least 4,096, so the instructions, a question of 1,000 characters and the output limit always fit.
    /// </summary>
    [Range(4096, 1_048_576)]
    public int ChatContextTokens { get; set; } = 4096;

    /// <summary>Retries after the first attempt, only for timeouts, network failures, <c>408</c>, <c>429</c>, <c>500</c>, <c>502</c>, <c>503</c> and <c>504</c>.</summary>
    [Range(0, 5)]
    public int MaxRetries { get; set; } = 2;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Endpoint is not null && !(Endpoint.IsAbsoluteUri && Endpoint.Scheme is "http" or "https"))
        {
            yield return new ValidationResult("Ai:Endpoint must be an absolute http or https URL.", [nameof(Endpoint)]);
        }

        if (EmbeddingTimeout <= TimeSpan.Zero)
        {
            yield return new ValidationResult("Ai:EmbeddingTimeout must be positive.", [nameof(EmbeddingTimeout)]);
        }

        if (ChatTimeout <= TimeSpan.Zero)
        {
            yield return new ValidationResult("Ai:ChatTimeout must be positive.", [nameof(ChatTimeout)]);
        }
    }
}
