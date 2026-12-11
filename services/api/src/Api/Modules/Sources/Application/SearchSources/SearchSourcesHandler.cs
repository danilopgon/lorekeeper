using Api.SharedKernel;
using FluentValidation;
using MediatR;

namespace Api.Modules.Sources.Application.SearchSources;

public sealed class SearchSourcesHandler(
    IValidator<SearchSourcesQuery> validator,
    SourceLookup lookup,
    ISourceQueries sources) : IRequestHandler<SearchSourcesQuery, Result<SourceSearchDto>>
{
    public async Task<Result<SourceSearchDto>> Handle(SearchSourcesQuery query, CancellationToken cancellationToken)
    {
        var campaignId = await lookup.FindCampaignAsync(query.CampaignId, cancellationToken);
        if (!campaignId.IsSuccess)
        {
            return campaignId.Error!;
        }

        if (await validator.ShapeErrorAsync(query, cancellationToken) is { } shapeError)
        {
            return shapeError;
        }

        var results = await sources.SearchAsync(
            campaignId.Value,
            query.Query!.Trim(),
            query.Limit ?? SearchSourcesValidator.DefaultLimit,
            cancellationToken);
        return new SourceSearchDto(results);
    }
}

public sealed record SearchSourcesQuery(string CampaignId, string? Query, int? Limit) : IRequest<Result<SourceSearchDto>>;

public sealed record SourceSearchDto(IReadOnlyList<SourceSearchResultDto> Results);

public sealed record SourceSearchResultDto(
    string SourceId,
    string SourceTitle,
    string ChunkId,
    IReadOnlyList<string> HeadingPath,
    int StartLine,
    int EndLine,
    string Text);

public sealed class SearchSourcesValidator : AbstractValidator<SearchSourcesQuery>
{
    public const int DefaultLimit = 20;
    public const int MaxLimit = 50;
    public const int MaxQueryLength = 200;

    public SearchSourcesValidator()
    {
        RuleFor(query => query.Query)
            .Must(text => !string.IsNullOrWhiteSpace(text) && text.Trim().Length <= MaxQueryLength)
            .WithErrorCode("source_search_query_invalid")
            .WithMessage($"Send a search text of 1 to {MaxQueryLength} characters.");
        RuleFor(query => query.Limit)
            .InclusiveBetween(1, MaxLimit)
            .When(query => query.Limit is not null)
            .WithErrorCode("source_search_limit_invalid")
            .WithMessage($"Send a limit from 1 to {MaxLimit}.");
    }
}
