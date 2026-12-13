using System.Collections.Concurrent;
using System.Threading.Channels;
using Api.Common.Ai;
using Api.Modules.Chat.Application;
using Api.Modules.Chat.Application.AnswerChatTurn;
using Api.Modules.Chat.Domain;
using Api.SharedKernel;
using MediatR;
using Microsoft.Extensions.Options;

namespace Api.Modules.Chat.Infrastructure.Turns;

/// <summary>
/// Runs each turn on its own task, in its own scope, under the application's stopping token and the turn timeout,
/// never under the request's: a client that leaves does not stop its answer (`03`, ChatTurn).
/// </summary>
public sealed class ChatTurnRunner(
    IServiceScopeFactory scopeFactory,
    IHostApplicationLifetime lifetime,
    IOptions<ChatOptions> options,
    TimeProvider timeProvider,
    ILogger<ChatTurnRunner> logger) : IChatTurnRunner
{
    private readonly ConcurrentDictionary<Guid, Task> _running = new();

    /// <summary>The turns still being answered; tests wait on them.</summary>
    public IReadOnlyCollection<Task> Running => [.. _running.Values];

    public ChannelReader<ChatTurnMessage> Start(ChatTurnWork turn)
    {
        var events = Channel.CreateUnbounded<ChatTurnMessage>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        events.Writer.TryWrite(new ChatTurnMessage(
            ChatTurnEventNames.TurnStarted,
            new ChatTurnStartedEventDto(CanonicalUuid.Format(turn.CampaignId), CanonicalUuid.Format(turn.ThreadId), turn.Started)));

        var running = Task.Run(() => RunAsync(turn, events.Writer));
        _running[turn.TurnId] = running;
        _ = running.ContinueWith(_ => _running.TryRemove(turn.TurnId, out var _), TaskScheduler.Default);
        return events.Reader;
    }

    private async Task RunAsync(ChatTurnWork turn, ChannelWriter<ChatTurnMessage> events)
    {
        var stopping = lifetime.ApplicationStopping;
        using var deadline = new CancellationTokenSource(options.Value.TurnTimeout, timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stopping, deadline.Token);
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var outcome = await scope.ServiceProvider.GetRequiredService<ISender>()
                .Send(new AnswerChatTurnCommand(turn, events), linked.Token);
            if (outcome.Value == AnswerChatTurnOutcome.Gone)
            {
                // The thread was deleted while it answered: its stream still ends with one final event (`06`).
                Failed(turn, events, ChatTurnErrors.InterruptedCode);
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // The turn stays streaming; the next start fails it as interrupted (`03`).
            Failed(turn, events, ChatTurnErrors.InterruptedCode);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            logger.LogWarning("Chat turn {TurnId} ran past its {Timeout} timeout.", turn.TurnId, options.Value.TurnTimeout);
            await FailAsync(turn, events, AiErrors.Unavailable.Code);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Chat turn {TurnId} stopped unexpectedly.", turn.TurnId);
            await FailAsync(turn, events, ChatTurnErrors.InterruptedCode);
        }
        finally
        {
            events.TryComplete();
        }
    }

    /// <summary>Stores the failure in a fresh scope, as the turn's own may hold a failed save, then ends the stream.</summary>
    private async Task FailAsync(ChatTurnWork work, ChannelWriter<ChatTurnMessage> events, string errorCode)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var chats = scope.ServiceProvider.GetRequiredService<IChatRepository>();
            var turn = await chats.FindTurnAsync(work.CampaignId, work.TurnId, lifetime.ApplicationStopping);
            if (turn?.State == ChatTurnState.Streaming)
            {
                turn.Fail(errorCode, timeProvider.GetUtcNow());
                await chats.SaveChangesAsync(lifetime.ApplicationStopping);
            }
        }
        catch (Exception exception)
        {
            // Left streaming, the turn is failed as interrupted at the next start.
            logger.LogError(exception, "Chat turn {TurnId} could not be marked failed.", work.TurnId);
        }

        Failed(work, events, errorCode);
    }

    private static void Failed(ChatTurnWork turn, ChannelWriter<ChatTurnMessage> events, string errorCode) =>
        events.TryWrite(new ChatTurnMessage(
            ChatTurnEventNames.TurnFailed,
            new ChatTurnFailedEventDto(
                CanonicalUuid.Format(turn.CampaignId), CanonicalUuid.Format(turn.ThreadId), CanonicalUuid.Format(turn.TurnId), errorCode)));
}
