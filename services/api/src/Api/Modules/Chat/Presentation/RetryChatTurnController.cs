using Api.Common.Presentation.OpenApi;
using Api.Modules.Chat.Application;
using Api.Modules.Chat.Application.RetryChatTurn;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Modules.Chat.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/chat/threads/{threadId}/turns/{turnId}/retry")]
[Tags("Chat")]
public sealed class RetryChatTurnController(ISender sender, ChatTurnEventStream eventStream) : ControllerBase
{
    [HttpPost(Name = "RetryChatTurn")]
    [EndpointSummary("Retry the last Chat turn")]
    [EndpointDescription(
        "Answers the thread's last turn again after it failed, with the same question; the events are those of asking.")]
    [ServerSentEvents(
        typeof(ChatTurnStartedEventDto),
        typeof(ChatAnswerDeltaEventDto),
        typeof(ChatCitationEventDto),
        typeof(ChatTurnCompletedEventDto),
        typeof(ChatTurnFailedEventDto))]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task RetryChatTurn(string campaignId, string threadId, string turnId)
    {
        var started = await sender.Send(new RetryChatTurnCommand(campaignId, threadId, turnId), HttpContext.RequestAborted);
        await eventStream.WriteAsync(this, started);
    }
}
