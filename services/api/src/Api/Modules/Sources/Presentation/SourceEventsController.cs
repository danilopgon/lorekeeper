using System.Text.Json;
using Api.Common.Presentation;
using Api.Common.Presentation.OpenApi;
using Api.Modules.Sources.Application;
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
        "Server-sent events for one campaign: `source-changed` carries a SourceDto and `source-removed` a SourceRemovedEventDto. " +
        "A `: ping` comment is sent every 15 seconds. Events are not replayed: load the source list after every (re)connection.")]
    [ServerSentEvents(typeof(SourceDto), typeof(SourceRemovedEventDto))]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task StreamSourceEvents(string campaignId)
    {
        var stopping = HttpContext.RequestAborted;
        var result = await sender.Send(new StreamSourceEventsQuery(campaignId), stopping);
        if (!result.IsSuccess)
        {
            await result.Error!.ToProblem().ExecuteResultAsync(ControllerContext);
            return;
        }

        // Subscribe before the headers reach the client: it reloads the source list once connected, and a change
        // committed between that reload and a later subscription would be lost.
        await using var messages = result.Value!.GetAsyncEnumerator(stopping);
        var next = messages.MoveNextAsync().AsTask();

        Response.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";

        try
        {
            await Response.Body.FlushAsync(stopping);
            await WriteAsync(messages, next, stopping);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
        }
    }

    private async Task WriteAsync(IAsyncEnumerator<SourceEventMessage> messages, Task<bool> next, CancellationToken stopping)
    {
        try
        {
            while (true)
            {
                var ping = Task.Delay(options.Value.PingInterval, timeProvider, stopping);
                if (await Task.WhenAny(next, ping) == ping)
                {
                    await ping;
                    await WriteRawAsync(": ping\n\n", stopping);
                    continue;
                }

                if (!await next)
                {
                    return;
                }

                var message = messages.Current;
                var data = JsonSerializer.Serialize(message.Data, message.Data.GetType(), jsonOptions.Value.JsonSerializerOptions);
                await WriteRawAsync($"event: {message.EventName}\ndata: {data}\n\n", stopping);
                next = messages.MoveNextAsync().AsTask();
            }
        }
        finally
        {
            // An enumerator cannot be disposed while a MoveNextAsync is still running; the abort token ends it.
            await ((Task)next).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task WriteRawAsync(string frame, CancellationToken stopping)
    {
        await Response.WriteAsync(frame, stopping);
        await Response.Body.FlushAsync(stopping);
    }
}

public sealed class SourceEventsOptions
{
    public const string SectionName = "Sources:Events";

    /// <summary>How often an idle stream sends a <c>: ping</c> comment (`06`).</summary>
    public TimeSpan PingInterval { get; set; } = TimeSpan.FromSeconds(15);
}
