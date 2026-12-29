using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.PublishedSources;
using Api.Modules.State.Application;
using FluentAssertions;

namespace Unit.Modules.State;

public sealed class ProposableSourceTests
{
    private static PublishedSource Occurred(bool proposesAutomatically) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow, KnowledgeStatusDto.Occurred, 3, 1_000, proposesAutomatically);

    [Fact]
    public void AnOccurredSessionWithASmallTextProposesOnItsOwn() =>
        ProposableSource.ProposesAutomatically(Occurred(proposesAutomatically: true)).Should().BeTrue();

    [Fact]
    public void TheFirstVersionOfASyncedSourceNeverProposesOnItsOwnButTheGmMayStillAsk()
    {
        var first = Occurred(proposesAutomatically: false);

        ProposableSource.ProposesAutomatically(first).Should().BeFalse();
        ProposableSource.Evaluate(first).Should().Be(StateProposableDto.Yes);
    }
}
