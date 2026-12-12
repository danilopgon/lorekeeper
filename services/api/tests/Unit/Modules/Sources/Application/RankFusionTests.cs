using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.RetrieveEvidence;
using Api.Modules.Sources.Application.SearchSources;
using FluentAssertions;

namespace Unit.Modules.Sources.Application;

public sealed class RankFusionTests
{
    private static readonly RetrievedChunk A = Chunk("a"), B = Chunk("b"), C = Chunk("c"), D = Chunk("d");

    [Fact]
    public void A_chunk_both_lists_rank_well_comes_before_one_only_a_single_list_ranks_first()
    {
        var fused = RankFusion.Fuse([[A, B, C], [B, D, A]], limit: 10);

        // B: 1/62 + 1/61; A: 1/61 + 1/63; D: 1/62; C: 1/63.
        fused.Should().Equal(B, A, D, C);
    }

    [Fact]
    public void Ties_go_to_the_better_single_rank_then_to_the_earlier_list()
    {
        RankFusion.Fuse([[A], [B]], limit: 10).Should().Equal(A, B);
        RankFusion.Fuse([[A, C], [D, B]], limit: 10).Should().Equal(A, D, C, B);
    }

    [Fact]
    public void Each_chunk_appears_once_and_the_limit_applies_after_fusion()
    {
        var fused = RankFusion.Fuse([[A, B, C, D], [D, C, B, A], [C]], limit: 2);

        // C: 1/63 + 1/62 + 1/61; A: 1/61 + 1/64; B: 1/62 + 1/63.
        fused.Should().Equal(C, A);
    }

    [Fact]
    public void An_empty_list_does_not_change_the_order_of_the_others()
    {
        RankFusion.Fuse([[A, B], []], limit: 10).Should().Equal(A, B);
    }

    private static RetrievedChunk Chunk(string text) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Fuente", KnowledgeStatusDto.Occurred, null, [], 1, 1, text);
}
