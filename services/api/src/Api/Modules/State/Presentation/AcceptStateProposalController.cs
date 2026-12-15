using Api.Common.Presentation;
using Api.Modules.State.Application;
using Api.Modules.State.Application.ReviewStateProposal;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Modules.State.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/state/proposals/{proposalId}/accept")]
[Tags("State")]
public sealed class AcceptStateProposalController(ISender sender) : ControllerBase
{
    [HttpPost(Name = "AcceptStateProposal")]
    [EndpointSummary("Accept a state proposal")]
    [EndpointDescription("Adds the fact, as proposed or with the key and value sent, to the entity with the given id or to a new one with the given name and kind.")]
    [ProducesResponseType(typeof(StateEntityDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<StateEntityDto>> AcceptStateProposal(string campaignId, string proposalId, [FromBody] AcceptStateProposalRequest? request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new AcceptStateProposalCommand(
            campaignId,
            proposalId,
            request?.Entity?.Id,
            request?.Entity?.Name,
            request?.Entity?.Kind,
            request?.Key,
            request?.Value), cancellationToken);
        return result.Match<ActionResult<StateEntityDto>>(found => Ok(found), error => error.ToProblem());
    }

    public sealed record AcceptStateProposalRequest(StateEntityChoiceRequest? Entity, string? Key = null, string? Value = null);

    /// <summary>The id of an existing entity, or the name and kind of a new one.</summary>
    public sealed record StateEntityChoiceRequest(string? Id = null, string? Name = null, string? Kind = null);
}
