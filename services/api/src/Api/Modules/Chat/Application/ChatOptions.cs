using System.ComponentModel.DataAnnotations;

namespace Api.Modules.Chat.Application;

public sealed class ChatOptions : IValidatableObject
{
    public const string SectionName = "Chat";

    /// <summary>
    /// The longest a turn may take, retrieval and generation together; past it the turn fails as
    /// <c>ai_provider_unavailable</c>. Each provider attempt still has its own timeout (`05`).
    /// </summary>
    public TimeSpan TurnTimeout { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>How often a turn's event stream sends a <c>: ping</c> comment (`06`).</summary>
    public TimeSpan PingInterval { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>The longest delay a .NET timer accepts, about 49.7 days.</summary>
    public static readonly TimeSpan MaxTimerDelay = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (TurnTimeout <= TimeSpan.Zero || TurnTimeout > MaxTimerDelay)
        {
            yield return new ValidationResult("Chat:TurnTimeout must be positive and at most 49 days.", [nameof(TurnTimeout)]);
        }

        if (PingInterval <= TimeSpan.Zero || PingInterval > MaxTimerDelay)
        {
            yield return new ValidationResult("Chat:PingInterval must be positive and at most 49 days.", [nameof(PingInterval)]);
        }
    }
}
