using Api.Common.Ai;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.Sources.Application.SearchSources;

/// <summary>
/// Semantic retrieval over a campaign's notes (`05`, Vector retrieval). It has no HTTP endpoint in 05B: the vector eval
/// uses it now, and Chat fuses it with lexical search in block 06.
/// </summary>
public sealed class SearchSourcesSemanticallyHandler(IEmbeddingGenerator embeddings, ISourceQueries sources)
    : IRequestHandler<SearchSourcesSemanticallyQuery, Result<IReadOnlyList<SourceSearchResultDto>>>
{
    public async Task<Result<IReadOnlyList<SourceSearchResultDto>>> Handle(SearchSourcesSemanticallyQuery query, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query.Question);
        ArgumentOutOfRangeException.ThrowIfLessThan(query.Limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(query.Limit, SearchSourcesValidator.MaxLimit);

        var embedded = await embeddings.GenerateAsync([query.Question.Trim()], cancellationToken);
        if (!embedded.IsSuccess)
        {
            return embedded.Error!;
        }

        var results = await sources.SearchSemanticallyAsync(
            query.CampaignId, embedded.Value.Model, embedded.Value.Vectors[0], query.Limit, cancellationToken);
        return Result<IReadOnlyList<SourceSearchResultDto>>.Success([.. results.Select(SourceSearchResultDto.From)]);
    }
}

public sealed record SearchSourcesSemanticallyQuery(Guid CampaignId, string Question, int Limit = SearchSourcesValidator.DefaultLimit)
    : IRequest<Result<IReadOnlyList<SourceSearchResultDto>>>;
