using System.ClientModel;
using System.Text.Json;
using Api.SharedKernel;

namespace Api.Common.Ai.Infrastructure;

/// <summary>Turns what the OpenAI client throws, after its own retries, into a port error.</summary>
internal static class ProviderFailures
{
    /// <summary>The error for <paramref name="exception"/>, or null when it is not a provider failure and must propagate.</summary>
    public static Error? Classify(Exception exception, CancellationToken callerToken) => exception switch
    {
        ProviderFailureException failure => failure.Error,
        OperationCanceledException when callerToken.IsCancellationRequested => null,
        // After its last retry the client wraps the final attempt's exception ("Retry failed after N tries").
        AggregateException { InnerExceptions: [.., var last] } => Classify(last, callerToken),
        OperationCanceledException => AiErrors.Unavailable, // the attempt's network timeout
        ClientResultException { Status: 0 } => AiErrors.Unavailable, // no HTTP response at all
        ClientResultException { Status: 408 or 429 or >= 500 } => AiErrors.Unavailable,
        ClientResultException => AiErrors.Rejected,
        HttpRequestException or IOException => AiErrors.Unavailable,
        // A disposed client or transport is our fault, not the provider's: let it crash rather than blame the response.
        ObjectDisposedException => null,
        // What the OpenAI client throws while reading a successful response whose body breaks the API's shape.
        JsonException or FormatException or InvalidOperationException or ArgumentOutOfRangeException or KeyNotFoundException
            => AiErrors.InvalidResponse,
        _ => null
    };
}
