using System.Text.Json;
using System.Threading.Channels;
using Api.Common.Presentation;
using Api.Modules.Chat.Application;
using Api.SharedKernel;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Api.Modules.Chat.Presentation;

/// <summary>
/// Writes a turn's events as <c>text/event-stream</c> (`06`). Leaving early only stops the writing: the turn goes on
/// in the runner and the client reloads the thread to see how it ended.
/// </summary>
public sealed class ChatTurnEventStream(IOptions<JsonOptions> jsonOptions, IOptions<ChatOptions> options, TimeProvider timeProvider)
{
    public async Task WriteAsync(ControllerBase controller, Result<ChannelReader<ChatTurnMessage>> started)
    {
        if (!started.IsSuccess)
        {
            // A streaming action cannot return an ActionResult once it may write the body, so errors are executed here.
            await started.Error!.ToProblem().ExecuteResultAsync(controller.ControllerContext);
            return;
        }

        var response = controller.Response;
        var aborted = controller.HttpContext.RequestAborted;
        var events = started.Value!;
        using var stream = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        var stopping = stream.Token;
        var next = events.WaitToReadAsync(stopping).AsTask();
        try
        {
            response.ContentType = "text/event-stream";
            response.Headers.CacheControl = "no-cache";
            response.Headers["X-Accel-Buffering"] = "no";
            await response.Body.FlushAsync(stopping);

            var ping = NextPing(stopping);
            while (true)
            {
                if (await Task.WhenAny(next, ping) == ping)
                {
                    await ping;
                    await WriteRawAsync(response, ": ping\n\n", stopping);
                    ping = NextPing(stopping);
                    continue;
                }

                if (!await next)
                {
                    return;
                }

                while (events.TryRead(out var message))
                {
                    var data = JsonSerializer.Serialize(message.Data, message.Data.GetType(), jsonOptions.Value.JsonSerializerOptions);
                    await WriteRawAsync(response, $"event: {message.EventName}\ndata: {data}\n\n", stopping);
                }

                next = events.WaitToReadAsync(stopping).AsTask();
            }
        }
        catch (OperationCanceledException) when (aborted.IsCancellationRequested)
        {
        }
        finally
        {
            await stream.CancelAsync();
            await ((Task)next).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>One ping timer at a time: it is replaced only after it fires, so a burst of events creates no timers.</summary>
    private Task NextPing(CancellationToken stopping) => Task.Delay(options.Value.PingInterval, timeProvider, stopping);

    private static async Task WriteRawAsync(HttpResponse response, string frame, CancellationToken stopping)
    {
        await response.WriteAsync(frame, stopping);
        await response.Body.FlushAsync(stopping);
    }
}
