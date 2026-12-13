using Api.Common.Presentation.OpenApi;
using Api.Modules.Chat.Application;
using Api.Modules.Chat.Application.AskChatQuestion;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Modules.Chat.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/chat/threads/{threadId}/turns")]
[Tags("Chat")]
public sealed class AskChatQuestionController(ISender sender, ChatTurnEventStream eventStream) : ControllerBase
{
    [HttpPost(Name = "AskChatQuestion")]
    [EndpointSummary("Ask a question in a Chat thread")]
    [EndpointDescription(
        "Starts a turn and streams its answer as server-sent events: `turn-started`, then `citation` and `answer-delta` " +
        "events, and exactly one `turn-completed` or `turn-failed`. Each citation comes before the first delta that shows " +
        "its number. A `: ping` comment is sent periodically (15 s by default). Closing the request does not stop the " +
        "turn: load the thread to see how it ended.")]
    [ServerSentEvents(
        typeof(ChatTurnStartedEventDto),
        typeof(ChatAnswerDeltaEventDto),
        typeof(ChatCitationEventDto),
        typeof(ChatTurnCompletedEventDto),
        typeof(ChatTurnFailedEventDto))]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task AskChatQuestion(string campaignId, string threadId, [FromBody] AskChatQuestionRequest? request)
    {
        var started = await sender.Send(new AskChatQuestionCommand(campaignId, threadId, request?.Question), HttpContext.RequestAborted);
        await eventStream.WriteAsync(this, started);
    }
}
