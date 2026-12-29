using Api.Modules.Sources.Application.Notion;
using Api.Modules.Sources.Domain;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.Sources.Application.IncludeNotionPage;

/// <summary>
/// Includes an excluded page again (`06`, <c>DELETE /notion/exclusions/{notionPageId}</c>). Its link keeps its place in
/// the tree but no longer names a source, so the next sync imports the page as a new source; the removed source's
/// tombstone stays.
/// </summary>
public sealed class IncludeNotionPageHandler(SourceLookup lookup, INotionRepository notion)
    : IRequestHandler<IncludeNotionPageCommand, Result<Unit>>
{
    public async Task<Result<Unit>> Handle(IncludeNotionPageCommand command, CancellationToken cancellationToken)
    {
        var campaignId = await lookup.FindCampaignAsync(command.CampaignId, cancellationToken);
        if (!campaignId.IsSuccess)
        {
            return campaignId.Error!;
        }

        var pageId = NotionPageIdParser.ParseId(command.NotionPageId);
        if (!pageId.IsSuccess)
        {
            return pageId.Error!;
        }

        return await notion.DeleteExclusionAsync(campaignId.Value, pageId.Value, cancellationToken)
            ? Unit.Value
            : NotionConnectionErrors.ExclusionNotFound;
    }
}

public sealed record IncludeNotionPageCommand(string CampaignId, string NotionPageId) : IRequest<Result<Unit>>;
