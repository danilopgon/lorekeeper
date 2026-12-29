using System.ComponentModel.DataAnnotations;

namespace Api.Modules.Sources.Infrastructure.Notion;

/// <summary>
/// How Sources reads Notion (`06`, External integrations; `09`). Without a token, Notion is not configured. The page
/// limit and the sync runs are configured in the same section through <see cref="Application.SyncNotion.NotionSyncOptions"/>.
/// </summary>
public sealed class NotionOptions : IValidatableObject
{
    public const string SectionName = "Notion";

    /// <summary>The installation's internal-integration token: a secret, never returned, shown or logged (`07`).</summary>
    public string? Token { get; set; }

    /// <summary>Per request.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Retries after the first attempt for a <c>429</c>, a <c>5xx</c>, a timeout or a network failure.</summary>
    [Range(0, 6)]
    public int MaxRetries { get; set; } = 3;

    /// <summary>Delay before the first retry when Notion sends no <c>Retry-After</c>; it doubles on each retry.</summary>
    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Requests per second for the whole installation; Notion allows about 3.</summary>
    [Range(0.1, 10)]
    public double RequestsPerSecond { get; set; } = 3;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Token);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Timeout <= TimeSpan.Zero)
        {
            yield return new ValidationResult("Notion:Timeout must be positive.", [nameof(Timeout)]);
        }

        if (RetryBaseDelay < TimeSpan.Zero)
        {
            yield return new ValidationResult("Notion:RetryBaseDelay must not be negative.", [nameof(RetryBaseDelay)]);
        }
    }
}
