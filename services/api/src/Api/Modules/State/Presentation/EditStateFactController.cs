using Api.Common.Presentation;
using Api.Modules.State.Application;
using Api.Modules.State.Application.EditStateFact;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Modules.State.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/state/facts/{factId}")]
[Tags("State")]
public sealed class EditStateFactController(ISender sender) : ControllerBase
{
    [HttpPatch(Name = "EditStateFact")]
    [EndpointSummary("Edit a state fact")]
    [EndpointDescription("Changes key or value and marks the fact as edited; its citation stays. Absent or null fields stay as they are.")]
    [ProducesResponseType(typeof(StateFactDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<StateFactDto>> EditStateFact(string campaignId, string factId, [FromBody] EditStateFactRequest? request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new EditStateFactCommand(campaignId, factId, request?.Key, request?.Value), cancellationToken);
        return result.Match<ActionResult<StateFactDto>>(found => Ok(found), error => error.ToProblem());
    }

    public sealed record EditStateFactRequest(string? Key = null, string? Value = null);
}
