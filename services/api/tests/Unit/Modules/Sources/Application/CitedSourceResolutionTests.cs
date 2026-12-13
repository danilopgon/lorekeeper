using Api.Modules.Sources.Application.ResolveCitedSource;
using FluentAssertions;

namespace Unit.Modules.Sources.Application;

public sealed class CitedSourceResolutionTests
{
    private static readonly Guid CampaignId = Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7");
    private static readonly Guid SourceId = Guid.Parse("3f1c6b7e-2a4d-4e8f-9b1a-5c6d7e8f9a0b");
    private static readonly Guid CitedVersion = Guid.Parse("a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d");
    private static readonly Guid NewVersion = Guid.Parse("b2c3d4e5-f6a7-4b8c-9d0e-1f2a3b4c5d6e");

    private static readonly PublishedChunk Intro = new(Guid.Parse("11111111-1111-4111-8111-111111111111"), [], 1, 2);
    private static readonly PublishedChunk Harbour = new(Guid.Parse("22222222-2222-4222-8222-222222222222"), ["Puerto Gris"], 3, 5);
    private static readonly PublishedChunk HarbourMore = new(Guid.Parse("33333333-3333-4333-8333-333333333333"), ["Puerto Gris"], 6, 9);

    private static ResolveCitedSourceQuery Citation(Guid chunkId, params string[] headingPath) =>
        new(CampaignId, SourceId, CitedVersion, chunkId, headingPath);

    private static PublishedChunks Published(Guid versionId, params PublishedChunk[] chunks) => new(SourceId, versionId, chunks);

    [Fact]
    public void A_source_still_publishing_the_cited_version_is_available_and_links_to_the_cited_chunk()
    {
        var resolved = CitedSourceResolution.Resolve(Citation(HarbourMore.Id, "Puerto Gris"), Published(CitedVersion, Intro, Harbour, HarbourMore));

        resolved.Should().Be(new CitedSource(CitedSourceState.Available, new CitedChunk(SourceId, HarbourMore.Id, 6, 9)));
    }

    [Fact]
    public void An_updated_source_links_to_the_first_chunk_with_the_same_heading_path()
    {
        var resolved = CitedSourceResolution.Resolve(Citation(Guid.NewGuid(), "Puerto Gris"), Published(NewVersion, Intro, Harbour, HarbourMore));

        resolved.Should().Be(new CitedSource(CitedSourceState.Updated, new CitedChunk(SourceId, Harbour.Id, 3, 5)));
    }

    [Fact]
    public void An_updated_source_with_no_chunk_under_the_heading_links_to_its_start()
    {
        var resolved = CitedSourceResolution.Resolve(Citation(Guid.NewGuid(), "Faro"), Published(NewVersion, Intro, Harbour));

        resolved.Should().Be(new CitedSource(CitedSourceState.Updated, new CitedChunk(SourceId, Intro.Id, 1, 2)));
    }

    [Fact]
    public void Heading_paths_match_whole_and_in_order()
    {
        PublishedChunk nested = new(Guid.NewGuid(), ["Puerto Gris", "Muelles"], 1, 4);
        PublishedChunk exact = new(Guid.NewGuid(), ["Muelles"], 5, 8);

        var resolved = CitedSourceResolution.Resolve(Citation(Guid.NewGuid(), "Muelles"), Published(NewVersion, nested, exact));

        resolved.Current!.ChunkId.Should().Be(exact.Id);
    }

    [Fact]
    public void A_source_with_nothing_published_is_removed_with_no_link()
    {
        CitedSourceResolution.Resolve(Citation(Harbour.Id, "Puerto Gris"), published: null)
            .Should().Be(new CitedSource(CitedSourceState.Removed, null));
    }
}
