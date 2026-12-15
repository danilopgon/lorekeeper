using Api.Common.Presentation;
using Api.Modules.State.Application;
using Api.Modules.State.Application.EditStateEntity;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Modules.State.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/state/entities/{entityId}")]
[Tags("State")]
public sealed class EditStateEntityController(ISender sender) : ControllerBase
{
    [HttpPatch(Name = "EditStateEntity")]
    [EndpointSummary("Edit a state entity")]
    [EndpointDescription("Changes any of name, aliases and kind; absent or null fields stay as they are, and aliases replace the whole list.")]
    [ProducesResponseType(typeof(StateEntityDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<StateEntityDto>> EditStateEntity(string campaignId, string entityId, [FromBody] EditStateEntityRequest? request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new EditStateEntityCommand(campaignId, entityId, request?.Name, request?.Aliases, request?.Kind), cancellationToken);
        return result.Match<ActionResult<StateEntityDto>>(found => Ok(found), error => error.ToProblem());
    }

    public sealed record EditStateEntityRequest(string? Name = null, IReadOnlyList<string?>? Aliases = null, string? Kind = null);
}
