using Api.Common.Presentation;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Api.Modules.Chat.Application.DeleteChatThread;

namespace Api.Modules.Chat.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/chat/threads/{threadId}")]
[Tags("Chat")]
public sealed class DeleteChatThreadController(ISender sender) : ControllerBase
{
    [HttpDelete(Name = "DeleteChatThread")]
    [EndpointSummary("Delete a Chat thread")]
    [EndpointDescription("Deletes the thread, its turns and their citations.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> DeleteChatThread(string campaignId, string threadId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new DeleteChatThreadCommand(campaignId, threadId), cancellationToken);
        return result.Match<IActionResult>(_ => NoContent(), error => error.ToProblem());
    }
}
