using Api.Common.Presentation;
using Api.Modules.State.Application;
using Api.Modules.State.Application.ListStateSources;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Modules.State.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/state/sources")]
[Tags("State")]
public sealed class StateSourcesGetController(ISender sender) : ControllerBase
{
    [HttpGet(Name = "ListStateSources")]
    [EndpointSummary("List sources with their state proposals")]
    [EndpointDescription("One per non-removed source: whether it can propose state changes, its published version's run and its pending proposals.")]
    [ProducesResponseType(typeof(StateSourceListDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<StateSourceListDto>> ListStateSources(string campaignId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new ListStateSourcesQuery(campaignId), cancellationToken);
        return result.Match<ActionResult<StateSourceListDto>>(list => Ok(list), error => error.ToProblem());
    }
}
