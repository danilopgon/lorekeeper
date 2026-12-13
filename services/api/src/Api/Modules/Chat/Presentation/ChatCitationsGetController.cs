using Api.Common.Presentation;
using Api.Modules.Chat.Application;
using Api.Modules.Chat.Application.GetChatCitation;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Modules.Chat.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/chat/citations")]
[Tags("Chat")]
public sealed class ChatCitationsGetController(ISender sender) : ControllerBase
{
    [HttpGet("{citationId}", Name = "GetChatCitation")]
    [EndpointSummary("Get a Chat citation")]
    [EndpointDescription(
        "The cited fragment as the answer used it, with its source as it is now: available, updated or removed, and the "
        + "chunk of the published version to link to.")]
    [ProducesResponseType(typeof(ChatCitationViewDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<ChatCitationViewDto>> GetChatCitation(string campaignId, string citationId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetChatCitationQuery(campaignId, citationId), cancellationToken);
        return result.Match<ActionResult<ChatCitationViewDto>>(view => Ok(view), error => error.ToProblem());
    }
}
