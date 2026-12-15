using Api.Common.Presentation;
using Api.Modules.State.Application.ReviewStateProposal;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Modules.State.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/state/proposals/{proposalId}/reject")]
[Tags("State")]
public sealed class RejectStateProposalController(ISender sender) : ControllerBase
{
    [HttpPost(Name = "RejectStateProposal")]
    [EndpointSummary("Reject a state proposal")]
    [EndpointDescription("The same source does not propose it again.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> RejectStateProposal(string campaignId, string proposalId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new RejectStateProposalCommand(campaignId, proposalId), cancellationToken);
        return result.Match<IActionResult>(_ => NoContent(), error => error.ToProblem());
    }
}
