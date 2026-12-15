using System.ComponentModel.DataAnnotations;

namespace Api.Modules.State.Application;

public sealed class StateProposalOptions : IValidatableObject
{
    public const string SectionName = "State:Proposals";

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Renewed before every batch, so it only has to outlast one request with its retries (`05`).</summary>
    public TimeSpan Lease { get; set; } = TimeSpan.FromMinutes(15);

    public int MaxAttempts { get; set; } = 3;

    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>The pause before following sources again after a failure, such as a database that is not reachable yet.</summary>
    public TimeSpan ResubscribeDelay { get; set; } = TimeSpan.FromSeconds(5);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (PollInterval <= TimeSpan.Zero || Lease <= TimeSpan.Zero || ResubscribeDelay <= TimeSpan.Zero)
        {
            yield return new ValidationResult(
                "State:Proposals:PollInterval, Lease and ResubscribeDelay must be positive.",
                [nameof(PollInterval), nameof(Lease), nameof(ResubscribeDelay)]);
        }

        if (MaxAttempts < 1 || RetryBaseDelay < TimeSpan.Zero)
        {
            yield return new ValidationResult(
                "State:Proposals:MaxAttempts must be at least 1 and RetryBaseDelay not negative.", [nameof(MaxAttempts), nameof(RetryBaseDelay)]);
        }
    }
}
