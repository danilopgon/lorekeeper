using Api.Common.Presentation;
using Api.Modules.Sources.Application.IncludeNotionPage;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Modules.Sources.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/notion/exclusions/{notionPageId}")]
[Tags("Notion")]
public sealed class NotionExclusionDeleteController(ISender sender) : ControllerBase
{
    [HttpDelete(Name = "IncludeNotionPage")]
    [EndpointSummary("Include an excluded Notion page again")]
    [EndpointDescription("The next sync imports the page as a new source.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> IncludeNotionPage(string campaignId, string notionPageId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new IncludeNotionPageCommand(campaignId, notionPageId), cancellationToken);

        return result.Match<IActionResult>(_ => NoContent(), error => error.ToProblem());
    }
}
