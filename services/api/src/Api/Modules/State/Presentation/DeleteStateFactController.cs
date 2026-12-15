using Api.Common.Presentation;
using Api.Modules.State.Application.DeleteStateFact;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Modules.State.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/state/facts/{factId}")]
[Tags("State")]
public sealed class DeleteStateFactController(ISender sender) : ControllerBase
{
    [HttpDelete(Name = "DeleteStateFact")]
    [EndpointSummary("Delete a state fact")]
    [EndpointDescription("Deletes the fact; an earlier value of the same key becomes current again.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> DeleteStateFact(string campaignId, string factId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new DeleteStateFactCommand(campaignId, factId), cancellationToken);
        return result.Match<IActionResult>(_ => NoContent(), error => error.ToProblem());
    }
}
