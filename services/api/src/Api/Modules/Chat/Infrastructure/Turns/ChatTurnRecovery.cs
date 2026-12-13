using System.Reflection;
using Api.Modules.Chat.Application;
using Api.Modules.Chat.Domain;
using Npgsql;

namespace Api.Modules.Chat.Infrastructure.Turns;

/// <summary>
/// At start, fails every turn left streaming by the previous run as <c>chat_turn_interrupted</c> (`03`, ChatTurn).
/// Hosted services start before the server accepts requests, so no turn of this run exists yet.
/// </summary>
public sealed class ChatTurnRecovery(IServiceScopeFactory scopeFactory, TimeProvider timeProvider, ILogger<ChatTurnRecovery> logger)
    : IHostedService
{
    /// <summary>The build starts the app to write the OpenAPI document; that run must not fail a running API's turns.</summary>
    private static bool GeneratingOpenApiDocument => Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!GeneratingOpenApiDocument)
        {
            await RecoverAsync(cancellationToken);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task<int> RecoverAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var chats = scope.ServiceProvider.GetRequiredService<IChatRepository>();
            var interrupted = await chats.FailStreamingTurnsAsync(ChatTurnErrors.InterruptedCode, timeProvider.GetUtcNow(), cancellationToken);
            if (interrupted > 0)
            {
                logger.LogWarning("{Count} Chat turn(s) were still streaming when the API stopped; they failed as interrupted.", interrupted);
            }

            return interrupted;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            // A database the migrate command has not reached yet has no turns to recover.
            logger.LogInformation("Chat tables do not exist yet; there are no turns to recover.");
            return 0;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Recovery never keeps the API from starting, as when the database is down or not configured (the build
            // generates the OpenAPI document without one). The turns stay streaming until a start that reaches it.
            logger.LogError(exception, "Chat turns left streaming could not be recovered.");
            return 0;
        }
    }
}
