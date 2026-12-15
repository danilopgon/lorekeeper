using Api.Common.Presentation;
using Api.Modules.State.Application;
using Api.Modules.State.Application.ReadState;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Modules.State.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/state/entities")]
[Tags("State")]
public sealed class StateEntitiesGetController(ISender sender) : ControllerBase
{
    [HttpGet(Name = "ListStateEntities")]
    [EndpointSummary("List state entities")]
    [EndpointDescription("The campaign's entities with their facts, by kind, then name.")]
    [ProducesResponseType(typeof(StateEntityListDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<StateEntityListDto>> ListStateEntities(string campaignId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new ListStateEntitiesQuery(campaignId), cancellationToken);
        return result.Match<ActionResult<StateEntityListDto>>(list => Ok(list), error => error.ToProblem());
    }

    [HttpGet("{entityId}", Name = "GetStateEntity")]
    [EndpointSummary("Get a state entity")]
    [EndpointDescription("The entity with its current facts, then the superseded ones.")]
    [ProducesResponseType(typeof(StateEntityDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<StateEntityDto>> GetStateEntity(string campaignId, string entityId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetStateEntityQuery(campaignId, entityId), cancellationToken);
        return result.Match<ActionResult<StateEntityDto>>(entity => Ok(entity), error => error.ToProblem());
    }
}
