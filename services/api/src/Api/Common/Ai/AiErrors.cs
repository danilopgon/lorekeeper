using Api.SharedKernel;

namespace Api.Common.Ai;

/// <summary>Provider failures. None of them is switched to another provider silently (`05`).</summary>
public static class AiErrors
{
    /// <summary>Timeout, network failure or a transient status after the configured retries.</summary>
    public static readonly Error Unavailable =
        Error.Unavailable("ai_provider_unavailable", "The AI provider did not respond. Try again later.");

    /// <summary>The provider refused the request, such as an unknown model or a bad key; retrying does not help.</summary>
    public static readonly Error Rejected =
        Error.Unavailable("ai_provider_rejected", "The AI provider rejected the request. Check the AI configuration.");

    /// <summary>The provider answered with something that breaks the port's contract.</summary>
    public static readonly Error InvalidResponse =
        Error.Unavailable("ai_provider_invalid_response", "The AI provider returned an invalid response.");

    /// <summary>The reply reached its output limit; a cut answer is never presented as complete (US-04.7).</summary>
    public static readonly Error Truncated =
        Error.Unavailable("ai_response_truncated", "The AI reply reached its output limit before it finished.");
}
