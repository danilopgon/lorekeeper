using Api.Modules.Sources.Domain;
using FluentAssertions;

namespace Unit.Modules.Sources.Domain;

public sealed class NotionPageIdParserTests
{
    private const string Id = "1a2b3c4d-5e6f-4a1b-8c2d-3e4f5a6b7c8d";

    [Theory]
    [InlineData("https://www.notion.so/Ciudad-de-Varn-1a2b3c4d5e6f4a1b8c2d3e4f5a6b7c8d")]
    [InlineData("https://www.notion.so/mi-espacio/Ciudad-de-Varn-1A2B3C4D5E6F4A1B8C2D3E4F5A6B7C8D?pvs=4")]
    [InlineData("https://www.notion.so/1a2b3c4d5e6f4a1b8c2d3e4f5a6b7c8d#9f8e7d6c5b4a4a1b8c2d3e4f5a6b7c8d")]
    [InlineData("https://mi-espacio.notion.site/Ciudad-1a2b3c4d5e6f4a1b8c2d3e4f5a6b7c8d/")]
    [InlineData("https://www.notion.so/Ciudad-1a2b3c4d-5e6f-4a1b-8c2d-3e4f5a6b7c8d")]
    [InlineData("1a2b3c4d5e6f4a1b8c2d3e4f5a6b7c8d")]
    [InlineData("  1A2B3C4D-5E6F-4A1B-8C2D-3E4F5A6B7C8D  ")]
    public void TheIdEndingTheLastPathSegmentIsTheRoot(string link) =>
        NotionPageIdParser.ParseLink(link).Value.Should().Be(Id);

    [Fact]
    public void APeekLinkNamesThePageInItsPParameterNotTheViewInV() =>
        NotionPageIdParser.ParseLink(
                "https://www.notion.so/espacio/9f8e7d6c5b4a4a1b8c2d3e4f5a6b7c8d?v=0a0b0c0d0e0f4a1b8c2d3e4f5a6b7c8d&p=1a2b3c4d5e6f4a1b8c2d3e4f5a6b7c8d&pm=s")
            .Value.Should().Be(Id);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("https://www.notion.so/Ciudad-de-Varn")]
    [InlineData("https://www.notion.so/1a2b3c4d5e6f4a1b8c2d3e4f5a6b7c8d/Ciudad")]
    [InlineData("https://www.notion.so/Ciudad?v=1a2b3c4d5e6f4a1b8c2d3e4f5a6b7c8d")]
    [InlineData("https://www.notion.so/9f8e7d6c5b4a4a1b8c2d3e4f5a6b7c8d?p=Ciudad")]
    [InlineData("1a2b3c4d5e6f4a1b8c2d3e4f5a6b7c8")]
    [InlineData("1a2b3c4d5e6f4a1b8c2d3e4f5a6b7c8g")]
    [InlineData("1a2b3c4d5e6f-4a1b-8c2d-3e4f5a6b7c8d")]
    public void TextWithoutAPageIdIsRefused(string? link) =>
        NotionPageIdParser.ParseLink(link).Error!.Code.Should().Be("notion_root_invalid");

    [Theory]
    [InlineData("1a2b3c4d5e6f4a1b8c2d3e4f5a6b7c8d", Id)]
    [InlineData("1A2B3C4D-5E6F-4A1B-8C2D-3E4F5A6B7C8D", Id)]
    public void AnIdFromTheApiIsReadDashedOrNot(string value, string expected) =>
        NotionPageIdParser.ParseId(value).Value.Should().Be(expected);

    [Theory]
    [InlineData("https://www.notion.so/1a2b3c4d5e6f4a1b8c2d3e4f5a6b7c8d")]
    [InlineData("not-an-id")]
    public void AnythingButAnIdIsAnInvalidPageId(string value) =>
        NotionPageIdParser.ParseId(value).Error!.Code.Should().Be("notion_page_id_invalid");

    [Fact]
    public void ThePageOpensInNotionByItsUndashedId() =>
        NotionPageIdParser.Url(Id).Should().Be("https://www.notion.so/1a2b3c4d5e6f4a1b8c2d3e4f5a6b7c8d");
}
