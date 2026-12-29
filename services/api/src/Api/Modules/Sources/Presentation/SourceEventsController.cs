using Api.Common.Presentation;
using Api.Common.Presentation.OpenApi;
using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.Notion;
using Api.Modules.Sources.Application.StreamSourceEvents;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Api.Modules.Sources.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/sources/events")]
[Tags("Sources")]
public sealed class SourceEventsController(
    ISender sender,
    IOptions<JsonOptions> jsonOptions,
    IOptions<SourceEventsOptions> options,
    TimeProvider timeProvider) : ControllerBase
{
    [HttpGet(Name = "StreamSourceEvents")]
    [EndpointSummary("Stream source changes")]
    [EndpointDescription(
        "Server-sent events for one campaign: `source-changed` carries a SourceDto, `source-removed` a SourceRemovedEventDto " +
        "and `notion-sync-changed` the campaign's latest NotionSyncRunDto whenever a Notion sync run changes. " +
        "A `: ping` comment is sent periodically (15 s by default). Events are not replayed: load the source list and the Notion " +
        "connection after every (re)connection.")]
    [ServerSentEvents(typeof(SourceDto), typeof(SourceRemovedEventDto), typeof(NotionSyncRunDto))]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task StreamSourceEvents(string campaignId)
    {
        var result = await sender.Send(new StreamSourceEventsQuery(campaignId), HttpContext.RequestAborted);
        if (!result.IsSuccess)
        {
            // A streaming action cannot return an ActionResult once it may write the body, so errors are executed here.
            await result.Error!.ToProblem().ExecuteResultAsync(ControllerContext);
            return;
        }

        await ServerSentEventWriter.WriteAsync(
            this,
            result.Value.Select(message => new ServerSentEvent(message.EventName, message.Data)),
            options.Value.PingInterval,
            jsonOptions.Value.JsonSerializerOptions,
            timeProvider);
    }
}

public sealed class SourceEventsOptions
{
    public const string SectionName = "Sources:Events";

    /// <summary>How often an idle stream sends a <c>: ping</c> comment (`06`).</summary>
    public TimeSpan PingInterval { get; set; } = TimeSpan.FromSeconds(15);
}
