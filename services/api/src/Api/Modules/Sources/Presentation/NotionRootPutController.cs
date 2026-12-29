using Api.Common.Presentation;
using Api.Modules.Sources.Application.ConfigureNotionRoot;
using Api.Modules.Sources.Application.Notion;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Modules.Sources.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/notion/root")]
[Tags("Notion")]
public sealed class NotionRootPutController(ISender sender) : ControllerBase
{
    [HttpPut(Name = "ConfigureNotionRoot")]
    [EndpointSummary("Set the campaign's Notion root")]
    [EndpointDescription(
        "Reads the page from Notion, saves it as the root and queues a sync. Changing the root of a campaign with Notion " +
        "sources needs `confirm: true`; its sources stay until that sync.")]
    [ProducesResponseType(typeof(NotionDto), StatusCodes.Status202Accepted, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<ActionResult<NotionDto>> ConfigureNotionRoot(
        string campaignId,
        [FromBody] ConfigureNotionRootRequest? request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(new ConfigureNotionRootCommand(campaignId, request?.Page, request?.Confirm), cancellationToken);

        return result.Match<ActionResult<NotionDto>>(notion => Accepted(notion), error => error.ToProblem());
    }

    /// <param name="Page">A Notion link or page id.</param>
    public sealed record ConfigureNotionRootRequest(string? Page)
    {
        /// <summary>True to change the root of a campaign that has Notion sources.</summary>
        public bool? Confirm { get; init; }
    }
}
