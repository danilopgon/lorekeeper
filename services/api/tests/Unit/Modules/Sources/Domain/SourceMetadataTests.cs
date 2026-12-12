using Api.Modules.Sources.Domain;
using Api.SharedKernel;
using FluentAssertions;

namespace Unit.Modules.Sources.Domain;

public sealed class SourceMetadataTests
{
    [Fact]
    public void ValidMetadataIsParsedWithDefaults()
    {
        var metadata = SourceMetadata.Parse(" Sesión 3 ", null, null, null, null).Value;

        metadata.Title.Value.Should().Be("Sesión 3");
        metadata.Category.Should().BeNull();
        metadata.KnowledgeStatus.Should().Be(KnowledgeStatus.Unknown);
        metadata.SessionNumber.Should().Be(3, "an absent session number is proposed from the title");
    }

    [Fact]
    public void AGivenSessionNumberAndCanonStatusAreKept()
    {
        var metadata = SourceMetadata.Parse("Sesión 3", null, "canon", 5, "session: 7").Value;

        metadata.KnowledgeStatus.Should().Be(KnowledgeStatus.Canon);
        metadata.SessionNumber.Should().Be(5);
    }

    [Fact]
    public void EveryInvalidFieldIsReportedInFieldOrder()
    {
        var error = SourceMetadata.Parse(" ", "rumours", "rumoured", -1, null).Error!;

        error.Should().Be(Error.InvalidFields("Source metadata is invalid.",
        [
            new FieldError("title", "source_title_invalid"),
            new FieldError("category", "source_category_invalid"),
            new FieldError("knowledgeStatus", "source_knowledge_status_invalid"),
            new FieldError("sessionNumber", "source_session_number_invalid")
        ]));
    }
}
