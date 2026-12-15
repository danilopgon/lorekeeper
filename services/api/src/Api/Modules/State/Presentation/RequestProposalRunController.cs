using Api.Common.Presentation;
using Api.Modules.State.Application;
using Api.Modules.State.Application.RequestProposalRun;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Modules.State.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/state/sources/{sourceId}/runs")]
[Tags("State")]
public sealed class RequestProposalRunController(ISender sender) : ControllerBase
{
    [HttpPost(Name = "RequestStateProposalRun")]
    [EndpointSummary("Propose state changes from a source")]
    [EndpointDescription("Queues a run of the published version, or queues its finished run again. Sources over 200 KB are refused.")]
    [ProducesResponseType(typeof(StateSourceDto), StatusCodes.Status202Accepted, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<StateSourceDto>> RequestStateProposalRun(string campaignId, string sourceId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new RequestProposalRunCommand(campaignId, sourceId), cancellationToken);
        return result.Match<ActionResult<StateSourceDto>>(source => Accepted(source), error => error.ToProblem());
    }
}
