using Api.Common.Presentation;
using Api.Modules.State.Application;
using Api.Modules.State.Application.ReadState;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Modules.State.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/state/proposals")]
[Tags("State")]
public sealed class StateProposalsGetController(ISender sender) : ControllerBase
{
    [HttpGet(Name = "ListStateProposals")]
    [EndpointSummary("List pending state proposals")]
    [EndpointDescription("The proposals the GM has not decided, by session, then source, then fragment. Stale ones are left out.")]
    [ProducesResponseType(typeof(StateProposalListDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<StateProposalListDto>> ListStateProposals(string campaignId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new ListStateProposalsQuery(campaignId), cancellationToken);
        return result.Match<ActionResult<StateProposalListDto>>(found => Ok(found), error => error.ToProblem());
    }
}
