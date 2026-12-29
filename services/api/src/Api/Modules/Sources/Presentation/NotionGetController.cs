using Api.Common.Presentation;
using Api.Modules.Sources.Application.GetNotion;
using Api.Modules.Sources.Application.Notion;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Modules.Sources.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/notion")]
[Tags("Notion")]
public sealed class NotionGetController(ISender sender) : ControllerBase
{
    [HttpGet(Name = "GetNotion")]
    [EndpointSummary("Read the campaign's Notion connection")]
    [EndpointDescription("The root, the latest sync run and the excluded pages; says whether a token is configured, never the token.")]
    [ProducesResponseType(typeof(NotionDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<NotionDto>> GetNotion(string campaignId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetNotionQuery(campaignId), cancellationToken);

        return result.Match<ActionResult<NotionDto>>(notion => Ok(notion), error => error.ToProblem());
    }
}
