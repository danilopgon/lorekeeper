using System.ComponentModel.DataAnnotations;

namespace Api.Modules.Sources.Application.SyncNotion;

/// <summary>How Sources runs its Notion syncs (`03`, NotionSyncRun; `09`), from the <c>Notion</c> section.</summary>
public sealed class NotionSyncOptions : IValidatableObject
{
    public const string SectionName = "Notion";

    /// <summary>The most pages a campaign root may hold (US-06).</summary>
    [Range(1, 10_000)]
    public int MaxPages { get; set; } = 500;

    public NotionSyncRunOptions Sync { get; set; } = new();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Sync.PollInterval <= TimeSpan.Zero || Sync.Lease <= TimeSpan.Zero)
        {
            yield return new ValidationResult("Notion:Sync:PollInterval and Lease must be positive.", [nameof(Sync)]);
        }

        if (Sync.MaxAttempts < 1 || Sync.RetryBaseDelay < TimeSpan.Zero)
        {
            yield return new ValidationResult("Notion:Sync:MaxAttempts must be at least 1 and RetryBaseDelay not negative.", [nameof(Sync)]);
        }
    }
}

public sealed class NotionSyncRunOptions
{
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Renewed each time a page is staged, so it has to outlast the reading of one page with its retries, including the
    /// rows of every database that page shows.
    /// </summary>
    public TimeSpan Lease { get; set; } = TimeSpan.FromMinutes(5);

    public int MaxAttempts { get; set; } = 3;

    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(5);
}
