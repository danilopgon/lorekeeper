using Api.Common.Presentation;
using Api.Modules.Sources.Application.Notion;
using Api.Modules.Sources.Application.QueueNotionSync;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Modules.Sources.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/notion/syncs")]
[Tags("Notion")]
public sealed class NotionSyncsController(ISender sender) : ControllerBase
{
    [HttpPost(Name = "QueueNotionSync")]
    [EndpointSummary("Sync the campaign's Notion root")]
    [EndpointDescription("Queues a sync of the configured root; its progress streams as `notion-sync-changed` on the source events.")]
    [ProducesResponseType(typeof(NotionSyncRunDto), StatusCodes.Status202Accepted, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<ActionResult<NotionSyncRunDto>> QueueNotionSync(string campaignId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new QueueNotionSyncCommand(campaignId), cancellationToken);

        return result.Match<ActionResult<NotionSyncRunDto>>(run => Accepted(run), error => error.ToProblem());
    }
}
