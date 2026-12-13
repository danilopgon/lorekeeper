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
        // A retry reuses the turn id: each run removes only its own task.
        _ = running.ContinueWith(_ => _running.TryRemove(KeyValuePair.Create(turn.TurnId, running)), TaskScheduler.Default);
        return events.Reader;
    }

    private async Task RunAsync(ChatTurnWork turn, ChannelWriter<ChatTurnMessage> events)
    {
        var stopping = lifetime.ApplicationStopping;
        CancellationTokenSource? deadline = null;
        CancellationTokenSource? linked = null;
        try
        {
            deadline = new CancellationTokenSource(options.Value.TurnTimeout, timeProvider);
            linked = CancellationTokenSource.CreateLinkedTokenSource(stopping, deadline.Token);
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
        catch (OperationCanceledException) when (deadline?.IsCancellationRequested == true)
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
            linked?.Dispose();
            deadline?.Dispose();
            events.TryComplete();
        }
    }

    /// <summary>
    /// Stores the failure in a fresh scope, as the turn's own may hold a failed save, then ends the stream with what
    /// the turn now is: a turn deleted meanwhile was interrupted, and one that finished just before keeps its outcome.
    /// </summary>
    private async Task FailAsync(ChatTurnWork work, ChannelWriter<ChatTurnMessage> events, string errorCode)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var chats = scope.ServiceProvider.GetRequiredService<IChatRepository>();
            var turn = await chats.FindTurnAsync(work.CampaignId, work.TurnId, lifetime.ApplicationStopping);
            if (turn is null)
            {
                errorCode = ChatTurnErrors.InterruptedCode;
            }
            else if (turn.State == ChatTurnState.Streaming)
            {
                turn.Fail(errorCode, timeProvider.GetUtcNow());
                if (await chats.SaveChangesAsync(lifetime.ApplicationStopping) != ChatSaveOutcome.Saved)
                {
                    errorCode = ChatTurnErrors.InterruptedCode;
                }
            }
            else if (turn.State == ChatTurnState.Failed)
            {
                errorCode = turn.ErrorCode!;
            }
            else
            {
                // Completed in a save that committed as the turn was cancelled: the final turn carries the whole answer.
                errorCode = ChatTurnErrors.InterruptedCode;
                var thread = await scope.ServiceProvider.GetRequiredService<IChatQueries>()
                    .GetThreadAsync(work.CampaignId, work.ThreadId, lifetime.ApplicationStopping);
                if (thread?.Turns.SingleOrDefault(stored => stored.Id == CanonicalUuid.Format(work.TurnId)) is { } completed)
                {
                    events.TryWrite(new ChatTurnMessage(
                        ChatTurnEventNames.TurnCompleted,
                        new ChatTurnCompletedEventDto(CanonicalUuid.Format(work.CampaignId), CanonicalUuid.Format(work.ThreadId), completed)));
                    return;
                }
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
