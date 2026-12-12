using Api.Common.Ai;
using Api.Modules.Sources.Application.SearchSources;
using Api.Modules.Sources.Domain;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.Sources.Application.RetrieveEvidence;

/// <summary>
/// The evidence Chat answers from (`05`, Fusion): lexical and semantic candidates, plus the chunks of any session the
/// question names, fused by rank. A source whose vectors are not ready yet still arrives through the lexical list.
/// </summary>
public sealed class RetrieveEvidenceHandler(IEmbeddingGenerator embeddings, ISourceQueries sources)
    : IRequestHandler<RetrieveEvidenceQuery, Result<IReadOnlyList<RetrievedChunk>>>
{
    /// <summary>Candidates read from each list before fusion: the search maximum, so fusion sees past the final limit.</summary>
    public const int CandidateDepth = SearchSourcesValidator.MaxLimit;

    public async Task<Result<IReadOnlyList<RetrievedChunk>>> Handle(RetrieveEvidenceQuery query, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query.Question);
        ArgumentOutOfRangeException.ThrowIfLessThan(query.Limit, 1);

        var question = query.Question.Trim();

        // A question the embedding provider cannot embed fails the turn with its `ai_*` code (US-04.7): answering from
        // lexical results alone would hide the failure.
        var embedded = await embeddings.GenerateAsync([question], cancellationToken);
        if (!embedded.IsSuccess)
        {
            return embedded.Error!;
        }

        var lexical = await sources.SearchAsync(query.CampaignId, question, CandidateDepth, cancellationToken);
        var semantic = await sources.SearchSemanticallyAsync(
            query.CampaignId, embedded.Value.Model, embedded.Value.Vectors[0], CandidateDepth, cancellationToken);
        List<IReadOnlyList<RetrievedChunk>> rankings = [lexical, semantic];

        var sessions = SessionNumber.Mentioned(question);
        if (sessions.Count > 0)
        {
            rankings.Add(await sources.ChunksOfSessionsAsync(query.CampaignId, sessions, CandidateDepth, cancellationToken));
        }

        return Result<IReadOnlyList<RetrievedChunk>>.Success(RankFusion.Fuse(rankings, query.Limit));
    }
}

public sealed record RetrieveEvidenceQuery(Guid CampaignId, string Question, int Limit = SearchSourcesValidator.DefaultLimit)
    : IRequest<Result<IReadOnlyList<RetrievedChunk>>>;

/// <summary>Reciprocal Rank Fusion (`05`, Fusion): each list adds 1 / (k + rank) to a chunk; ranks start at 1.</summary>
public static class RankFusion
{
    /// <summary>The usual RRF constant; it keeps one list's top rank from outweighing agreement between lists.</summary>
    public const int K = 60;

    /// <summary>
    /// Chunks by fused score, highest first. Ties go to the chunk with the better single rank, then to the earlier list,
    /// then to its position in that list, so the order is reproducible.
    /// </summary>
    public static IReadOnlyList<RetrievedChunk> Fuse(IReadOnlyList<IReadOnlyList<RetrievedChunk>> rankings, int limit)
    {
        var fused = new Dictionary<Guid, Fused>();
        for (var list = 0; list < rankings.Count; list++)
        {
            for (var index = 0; index < rankings[list].Count; index++)
            {
                var chunk = rankings[list][index];
                var rank = index + 1;
                var score = 1.0 / (K + rank);
                fused[chunk.ChunkId] = fused.TryGetValue(chunk.ChunkId, out var seen)
                    ? seen with { Score = seen.Score + score, BestRank = Math.Min(seen.BestRank, rank) }
                    : new Fused(chunk, score, rank, list, rank);
            }
        }

        return [.. fused.Values
            .OrderByDescending(entry => entry.Score)
            .ThenBy(entry => entry.BestRank)
            .ThenBy(entry => entry.FirstList)
            .ThenBy(entry => entry.FirstRank)
            .Take(limit)
            .Select(entry => entry.Chunk)];
    }

    private sealed record Fused(RetrievedChunk Chunk, double Score, int BestRank, int FirstList, int FirstRank);
}
