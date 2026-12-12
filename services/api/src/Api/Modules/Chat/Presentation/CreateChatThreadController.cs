using Api.Common.Presentation;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Api.Modules.Chat.Application;
using Api.Modules.Chat.Application.CreateChatThread;

namespace Api.Modules.Chat.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/chat/threads")]
[Tags("Chat")]
public sealed class CreateChatThreadController(ISender sender) : ControllerBase
{
    [HttpPost(Name = "CreateChatThread")]
    [EndpointSummary("Create a Chat thread")]
    [EndpointDescription("Creates an empty thread with no title; it takes its title from its first question.")]
    [ProducesResponseType(typeof(ChatThreadDto), StatusCodes.Status201Created, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<ChatThreadDto>> CreateChatThread(string campaignId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new CreateChatThreadCommand(campaignId), cancellationToken);
        return result.Match<ActionResult<ChatThreadDto>>(
            thread => Created($"/api/campaigns/{thread.CampaignId}/chat/threads/{thread.Id}", thread),
            error => error.ToProblem());
    }
}
