using Api.Common.Presentation;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Api.Modules.Chat.Application;
using Api.Modules.Chat.Application.RenameChatThread;

namespace Api.Modules.Chat.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/chat/threads/{threadId}")]
[Tags("Chat")]
public sealed class RenameChatThreadController(ISender sender) : ControllerBase
{
    [HttpPatch(Name = "RenameChatThread")]
    [EndpointSummary("Rename a Chat thread")]
    [EndpointDescription("Sets the title to 1–120 characters, trimmed. Renaming does not change the thread's last activity.")]
    [ProducesResponseType(typeof(ChatThreadSummaryDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<ChatThreadSummaryDto>> RenameChatThread(
        string campaignId,
        string threadId,
        [FromBody] RenameChatThreadRequest? request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(new RenameChatThreadCommand(campaignId, threadId, request?.Title), cancellationToken);
        return result.Match<ActionResult<ChatThreadSummaryDto>>(thread => Ok(thread), error => error.ToProblem());
    }

    public sealed record RenameChatThreadRequest(string? Title);
}
