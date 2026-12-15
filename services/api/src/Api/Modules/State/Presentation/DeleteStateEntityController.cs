using Api.Common.Presentation;
using Api.Modules.State.Application.DeleteStateEntity;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Modules.State.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/state/entities/{entityId}")]
[Tags("State")]
public sealed class DeleteStateEntityController(ISender sender) : ControllerBase
{
    [HttpDelete(Name = "DeleteStateEntity")]
    [EndpointSummary("Delete a state entity")]
    [EndpointDescription("Deletes the entity and its facts. Its pending proposals stay, without a matched entity.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> DeleteStateEntity(string campaignId, string entityId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new DeleteStateEntityCommand(campaignId, entityId), cancellationToken);
        return result.Match<IActionResult>(_ => NoContent(), error => error.ToProblem());
    }
}
