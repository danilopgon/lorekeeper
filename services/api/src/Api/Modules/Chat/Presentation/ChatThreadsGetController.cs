using Api.Common.Presentation;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Api.Modules.Chat.Application;
using Api.Modules.Chat.Application.GetChatThread;
using Api.Modules.Chat.Application.ListChatThreads;

namespace Api.Modules.Chat.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/chat/threads")]
[Tags("Chat")]
public sealed class ChatThreadsGetController(ISender sender) : ControllerBase
{
    [HttpGet(Name = "ListChatThreads")]
    [EndpointSummary("List Chat threads")]
    [EndpointDescription("The campaign's threads, newest activity first.")]
    [ProducesResponseType(typeof(ChatThreadListDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<ChatThreadListDto>> ListChatThreads(string campaignId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new ListChatThreadsQuery(campaignId), cancellationToken);
        return result.Match<ActionResult<ChatThreadListDto>>(list => Ok(list), error => error.ToProblem());
    }

    [HttpGet("{threadId}", Name = "GetChatThread")]
    [EndpointSummary("Get a Chat thread")]
    [EndpointDescription("The thread with its turns in order and each turn's citations. A failed turn has no answer or citations.")]
    [ProducesResponseType(typeof(ChatThreadDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<ChatThreadDto>> GetChatThread(string campaignId, string threadId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetChatThreadQuery(campaignId, threadId), cancellationToken);
        return result.Match<ActionResult<ChatThreadDto>>(thread => Ok(thread), error => error.ToProblem());
    }
}
