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
        "A `: ping` comment is sent periodically (15 s by default). Events are not replayed: load the source list after every (re)connection.")]
    [ServerSentEvents(typeof(SourceDto), typeof(SourceRemovedEventDto))]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task StreamSourceEvents(string campaignId)
    {
        var aborted = HttpContext.RequestAborted;
        var result = await sender.Send(new StreamSourceEventsQuery(campaignId), aborted);
        if (!result.IsSuccess)
        {
            // A streaming action cannot return an ActionResult once it may write the body, so errors are executed here.
            await result.Error!.ToProblem().ExecuteResultAsync(ControllerContext);
            return;
        }

        // Ends the subscription on any exit, not only on client disconnect, so the pending read always completes.
        using var stream = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        var stopping = stream.Token;

        // Subscribe before the headers reach the client: it reloads the source list once connected, and a change
        // committed between that reload and a later subscription would be lost.
        var messages = result.Value!.GetAsyncEnumerator(stopping);
        var next = messages.MoveNextAsync().AsTask();
        try
        {
            Response.ContentType = "text/event-stream";
            Response.Headers.CacheControl = "no-cache";
            Response.Headers["X-Accel-Buffering"] = "no";
            await Response.Body.FlushAsync(stopping);

            var ping = NextPing(stopping);
            while (true)
            {
                if (await Task.WhenAny(next, ping) == ping)
                {
                    await ping;
                    await WriteRawAsync(": ping\n\n", stopping);
                    ping = NextPing(stopping);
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
        catch (OperationCanceledException) when (aborted.IsCancellationRequested)
        {
        }
        finally
        {
            // An enumerator cannot be disposed while a MoveNextAsync is still running: cancel it and wait for it first.
            await stream.CancelAsync();
            await ((Task)next).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await messages.DisposeAsync();
        }
    }

    /// <summary>One ping timer at a time: it is replaced only after it fires, so a burst of events creates no timers.</summary>
    private Task NextPing(CancellationToken stopping) => Task.Delay(options.Value.PingInterval, timeProvider, stopping);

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
