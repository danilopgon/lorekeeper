using Api.Common.Presentation;
using Api.Modules.State.Application;
using Api.Modules.State.Application.ReciteStateFact;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Modules.State.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/state/facts/{factId}/recite")]
[Tags("State")]
public sealed class ReciteStateFactController(ISender sender) : ControllerBase
{
    [HttpPost(Name = "ReciteStateFact")]
    [EndpointSummary("Cite a state fact again in its updated source")]
    [EndpointDescription("Looks for the fact in the source's current version; when a fragment states it, the citation moves there and the review flag clears.")]
    [ProducesResponseType(typeof(RecitedStateFactDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<ActionResult<RecitedStateFactDto>> ReciteStateFact(string campaignId, string factId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new ReciteStateFactCommand(campaignId, factId), cancellationToken);
        return result.Match<ActionResult<RecitedStateFactDto>>(recited => Ok(recited), error => error.ToProblem());
    }
}
