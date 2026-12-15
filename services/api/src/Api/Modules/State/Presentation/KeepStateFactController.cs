using Api.Common.Presentation;
using Api.Modules.State.Application;
using Api.Modules.State.Application.KeepStateFact;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Modules.State.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/state/facts/{factId}/keep")]
[Tags("State")]
public sealed class KeepStateFactController(ISender sender) : ControllerBase
{
    [HttpPost(Name = "KeepStateFact")]
    [EndpointSummary("Keep a state fact whose source changed")]
    [EndpointDescription("Confirms a fact flagged for review; it is flagged again if its source changes again.")]
    [ProducesResponseType(typeof(StateFactDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<StateFactDto>> KeepStateFact(string campaignId, string factId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new KeepStateFactCommand(campaignId, factId), cancellationToken);
        return result.Match<ActionResult<StateFactDto>>(found => Ok(found), error => error.ToProblem());
    }
}
