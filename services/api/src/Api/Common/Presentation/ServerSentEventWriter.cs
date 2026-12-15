using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace Api.Common.Presentation;

/// <summary>One server-sent event: its name and its JSON payload (`06`).</summary>
public sealed record ServerSentEvent(string Name, object Data);

/// <summary>Writes a module's live changes as <c>text/event-stream</c> until the client leaves or the events end (ADR-010).</summary>
public static class ServerSentEventWriter
{
    public static async Task WriteAsync(
        ControllerBase controller, IAsyncEnumerable<ServerSentEvent> events, TimeSpan pingInterval, JsonSerializerOptions json, TimeProvider timeProvider)
    {
        var response = controller.Response;
        var aborted = controller.HttpContext.RequestAborted;

        // Ends the subscription on any exit, not only on client disconnect, so the pending read always completes.
        using var stream = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        var stopping = stream.Token;

        // Subscribe before the headers reach the client: it reloads the state once connected, and a change committed
        // between that reload and a later subscription would be lost.
        var messages = events.GetAsyncEnumerator(stopping);
        var next = messages.MoveNextAsync().AsTask();
        try
        {
            response.ContentType = "text/event-stream";
            response.Headers.CacheControl = "no-cache";
            response.Headers["X-Accel-Buffering"] = "no";
            await response.Body.FlushAsync(stopping);

            // One ping timer at a time: it is replaced only after it fires, so a burst of events creates no timers.
            Task NextPing() => Task.Delay(pingInterval, timeProvider, stopping);
            var ping = NextPing();
            while (true)
            {
                if (await Task.WhenAny(next, ping) == ping)
                {
                    await ping;
                    await WriteRawAsync(response, ": ping\n\n", stopping);
                    ping = NextPing();
                    continue;
                }

                if (!await next)
                {
                    return;
                }

                var message = messages.Current;
                var data = JsonSerializer.Serialize(message.Data, message.Data.GetType(), json);
                await WriteRawAsync(response, $"event: {message.Name}\ndata: {data}\n\n", stopping);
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

    private static async Task WriteRawAsync(HttpResponse response, string frame, CancellationToken stopping)
    {
        await response.WriteAsync(frame, stopping);
        await response.Body.FlushAsync(stopping);
    }
}
