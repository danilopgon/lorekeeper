using Api.Modules.Sources.Application.Notion;
using Api.Modules.Sources.Domain;
using FluentAssertions;

namespace Unit.Modules.Sources.Application.Notion;

public sealed class NotionSourceMetadataTests
{
    private static NotionSourceMetadata From(string title, params NotionProperty[] properties) =>
        NotionSourceMetadata.From(new NotionPage("id", title, false, properties));

    [Theory]
    [InlineData("Preparación", KnowledgeStatus.Preparation)]
    [InlineData("preparacion", KnowledgeStatus.Preparation)]
    [InlineData("OCURRIDO", KnowledgeStatus.Occurred)]
    [InlineData("Canon", KnowledgeStatus.Unknown)]
    [InlineData("Borrador", KnowledgeStatus.Unknown)]
    public void TheEstadoSelectSetsTheKnowledgeStatusButNeverCanon(string option, KnowledgeStatus expected) =>
        From("Página", new NotionProperty("Estado", new NotionChoiceValue(option))).KnowledgeStatus.Should().Be(expected);

    [Fact]
    public void WithoutEstadoTheStatusIsUnknown()
    {
        From("Página").KnowledgeStatus.Should().Be(KnowledgeStatus.Unknown);
        From("Página", new NotionProperty("Estado", new NotionChoiceValue(null))).KnowledgeStatus.Should().Be(KnowledgeStatus.Unknown);
    }

    [Fact]
    public void TheSessionPropertyWinsOverTheTitle()
    {
        From("Sesión 3: El puente", new NotionProperty("Sesión", new NotionNumberValue(4))).SessionNumber.Should().Be(4);
        From("Plan", new NotionProperty("Session", new NotionNumberValue(7))).SessionNumber.Should().Be(7);
        From("Sesión 3: El puente").SessionNumber.Should().Be(3);
        From("Plan").SessionNumber.Should().BeNull();
    }

    [Theory]
    [InlineData(2.5)]
    [InlineData(-1)]
    [InlineData(10000)]
    public void ASessionPropertyOutsideTheRangeFallsBackToTheTitle(double number) =>
        From("Sesión 5", new NotionProperty("Sesión", new NotionNumberValue((decimal)number))).SessionNumber.Should().Be(5);

    [Fact]
    public void TitlesAreTrimmedAndAnEmptyOneIsSinTitulo()
    {
        From("  Taberna  ").Title.Should().Be("Taberna");
        From("   ").Title.Should().Be(NotionSourceMetadata.Untitled);
    }

    [Fact]
    public void ALongTitleIsCutAtTheLastSpaceWithAnEllipsis()
    {
        var title = string.Join(' ', Enumerable.Repeat("palabra", 30));

        var cut = From(title).Title;

        cut.Should().EndWith("palabra…");
        UnicodeLength(cut).Should().BeLessThanOrEqualTo(SourceTitle.MaxLength);
        SourceTitle.Create(cut).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void ALongTitleWithoutSpacesIsCutAtACharacterBoundary()
    {
        var cut = From(string.Concat(Enumerable.Repeat("🐉", 130))).Title;

        UnicodeLength(cut).Should().Be(SourceTitle.MaxLength);
        cut.Should().EndWith("🐉…");
    }

    private static int UnicodeLength(string text) => text.EnumerateRunes().Count();
}
