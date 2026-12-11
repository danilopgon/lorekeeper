using Api.Common.Presentation;
using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.GetSourceText;
using Api.Modules.Sources.Application.ListSources;
using Api.Modules.Sources.Application.SearchSources;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Modules.Sources.Presentation;

[ApiController]
[Route("api/campaigns/{campaignId}/sources")]
[Tags("Sources")]
public sealed class SourcesGetController(ISender sender) : ControllerBase
{
    [HttpGet(Name = "ListSources")]
    [EndpointSummary("List sources")]
    [EndpointDescription("Returns the campaign's non-removed sources, newest first.")]
    [ProducesResponseType(typeof(IReadOnlyList<SourceDto>), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<IReadOnlyList<SourceDto>>> ListSources(string campaignId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new ListSourcesQuery(campaignId), cancellationToken);

        return result.Match<ActionResult<IReadOnlyList<SourceDto>>>(sources => Ok(sources), error => error.ToProblem());
    }

    [HttpGet("search", Name = "SearchSources")]
    [EndpointSummary("Search sources")]
    [EndpointDescription("Lexical search over the published versions of the campaign's non-removed sources, most relevant fragment first.")]
    [ProducesResponseType(typeof(SourceSearchDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<SourceSearchDto>> SearchSources(
        string campaignId,
        [FromQuery] string? q,
        [FromQuery] int? limit,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(new SearchSourcesQuery(campaignId, q, limit), cancellationToken);

        return result.Match<ActionResult<SourceSearchDto>>(results => Ok(results), error => error.ToProblem());
    }

    [HttpGet("{sourceId}/text", Name = "GetSourceText")]
    [EndpointSummary("Get a source's published text")]
    [EndpointDescription("Returns the published text of one source with its chunk locators, to inspect a fragment in place.")]
    [ProducesResponseType(typeof(SourceTextDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<SourceTextDto>> GetSourceText(string campaignId, string sourceId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetSourceTextQuery(campaignId, sourceId), cancellationToken);

        return result.Match<ActionResult<SourceTextDto>>(text => Ok(text), error => error.ToProblem());
    }
}
