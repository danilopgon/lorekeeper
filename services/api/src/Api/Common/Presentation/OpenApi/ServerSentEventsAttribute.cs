namespace Api.Common.Presentation.OpenApi;

/// <summary>
/// Documents a <c>text/event-stream</c> 200 response whose event data is one of <paramref name="payloads"/>,
/// so the generated client gets a schema for each payload.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ServerSentEventsAttribute(params Type[] payloads) : Attribute
{
    public IReadOnlyList<Type> Payloads { get; } = payloads;
}
