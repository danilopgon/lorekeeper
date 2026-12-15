using Api.Common.Presentation;
using Api.Common.Presentation.OpenApi;
using Api.Modules.State.Application.StreamStateEvents;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Api.Modules.State.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/state/events")]
[Tags("State")]
public sealed class StateEventsController(
    ISender sender,
    IOptions<JsonOptions> jsonOptions,
    IOptions<StateEventsOptions> options,
    TimeProvider timeProvider) : ControllerBase
{
    [HttpGet(Name = "StreamStateEvents")]
    [EndpointSummary("Stream state changes")]
    [EndpointDescription(
        "Server-sent events for one campaign: `state-changed` carries a StateChangedEventDto. A `: ping` comment is sent " +
        "periodically (15 s by default). Events are not replayed: reload what is shown after every (re)connection.")]
    [ServerSentEvents(typeof(StateChangedEventDto))]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task StreamStateEvents(string campaignId)
    {
        var result = await sender.Send(new StreamStateEventsQuery(campaignId), HttpContext.RequestAborted);
        if (!result.IsSuccess)
        {
            // A streaming action cannot return an ActionResult once it may write the body, so errors are executed here.
            await result.Error!.ToProblem().ExecuteResultAsync(ControllerContext);
            return;
        }

        await ServerSentEventWriter.WriteAsync(
            this,
            result.Value.Select(changed => new ServerSentEvent(StateChangedEventDto.EventName, changed)),
            options.Value.PingInterval,
            jsonOptions.Value.JsonSerializerOptions,
            timeProvider);
    }
}

public sealed class StateEventsOptions
{
    public const string SectionName = "State:Events";

    /// <summary>How often an idle stream sends a <c>: ping</c> comment (`06`).</summary>
    public TimeSpan PingInterval { get; set; } = TimeSpan.FromSeconds(15);
}
