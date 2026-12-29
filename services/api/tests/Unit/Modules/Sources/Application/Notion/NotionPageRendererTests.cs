using Api.Modules.Sources.Application.Notion;
using Api.Modules.Sources.Domain.Chunking;
using FluentAssertions;

namespace Unit.Modules.Sources.Application.Notion;

public sealed class NotionPageRendererTests
{
    private static int _ids;

    private static NotionText T(string text, bool bold = false, bool italic = false, bool code = false, NotionTextKind kind = NotionTextKind.Text) =>
        new(text, kind, bold, italic, code);

    private static NotionBlock B(string type, string text = "", params NotionBlock[] children) =>
        new($"b{++_ids}", type, text.Length == 0 ? [] : [T(text)], children);

    private static string Render(params NotionBlock[] blocks) =>
        NotionPageRenderer.Render([], blocks, _ => null).Text;

    [Fact]
    public void TextBlocksBecomeMarkdown()
    {
        var text = Render(
            B("heading_1", "Ciudad de Varn"),
            B("paragraph", "Varn es un puerto."),
            B("heading_2", "Barrios"),
            B("bulleted_list_item", "El Muelle"),
            B("bulleted_list_item", "La Colina", B("bulleted_list_item", "La plaza")),
            B("numbered_list_item", "Primero"),
            B("numbered_list_item", "Después"),
            new NotionBlock("t", "to_do", [T("Preparar")], [], Checked: true),
            B("quote", "Quien gobierna el faro"),
            B("callout", "Secreto"),
            B("heading_3", "Fin"));

        text.Should().Be(
            "# Ciudad de Varn\n\nVarn es un puerto.\n\n## Barrios\n\n- El Muelle\n- La Colina\n  - La plaza\n1. Primero\n2. Después\n- [x] Preparar"
            + "\n\n> Quien gobierna el faro\n\n> Secreto\n\n### Fin");
    }

    [Fact]
    public void ContainersRenderTheirTitleAndChildren()
    {
        var text = Render(
            B("toggle", "Rumores", B("paragraph", "El farero vive.")),
            B("column_list", "", B("column", "", B("paragraph", "Norte")), B("column", "", B("paragraph", "Sur"))),
            B("synced_block", "", B("paragraph", "Regla de la casa")));

        text.Should().Be("Rumores\n\nEl farero vive.\n\nNorte\n\nSur\n\nRegla de la casa");
    }

    [Fact]
    public void ADividerNeverBecomesFrontmatter()
    {
        var text = Render(B("divider"), B("paragraph", "Entre separadores"), B("divider"));

        text.Should().Be("* * *\n\nEntre separadores\n\n* * *");
        MarkdownChunker.Chunk(text).Should().ContainSingle().Which.Text.Should().Contain("Entre separadores");
    }

    [Fact]
    public void CodeFencesOutgrowTheBackticksInsideThem()
    {
        Render(B("code", "1d20 + 3")).Should().Be("```\n1d20 + 3\n```");
        Render(B("code", "a ```` b")).Should().Be("`````\na ```` b\n`````");
    }

    [Fact]
    public void TablesEscapePipesAndHaveAHeaderOnlyWhenNotionHasOne()
    {
        NotionBlock Row(params string[] cells) => new($"r{++_ids}", "table_row", [], [], Cells: [.. cells.Select(cell => (IReadOnlyList<NotionText>)[T(cell)])]);
        var withHeader = new NotionBlock("t1", "table", [], [Row("PNJ", "Rol"), Row("Ilsa", "Capitana | jefa")], HasColumnHeader: true);
        var withoutHeader = new NotionBlock("t2", "table", [], [Row("a", "b")]);

        Render(withHeader).Should().Be("| PNJ | Rol |\n| --- | --- |\n| Ilsa | Capitana \\| jefa |");
        Render(withoutHeader).Should().Be("| a | b |");
    }

    [Fact]
    public void MediaIsCountedAsUnsupportedAndAnImageKeepsItsCaption()
    {
        var image = new NotionBlock("i", "image", [], [], Caption: [T("Mapa del puerto")]);
        var rendered = NotionPageRenderer.Render([], [image, B("file"), B("equation"), B("embed"), B("embed"), B("ai_block"), B("child_page"), B("link_to_page")], _ => null);

        rendered.Text.Should().Be("Mapa del puerto");
        rendered.Unsupported.Should().Equal(new Dictionary<string, int>
        {
            ["ai_block"] = 1,
            ["embed"] = 2,
            ["equation"] = 1,
            ["file"] = 1,
            ["image"] = 1
        });
    }

    [Fact]
    public void AnUnreadableSyncedCopyRendersNothingAndIsReported()
    {
        var copy = new NotionBlock("s", "synced_block", [], [], Unreadable: true);

        var rendered = NotionPageRenderer.Render([], [B("paragraph", "Antes"), copy], _ => null);

        rendered.Text.Should().Be("Antes");
        rendered.UnreadableSyncedBlock.Should().BeTrue();
    }

    [Fact]
    public void InlineTextKeepsEmphasisAndMentionsButDropsPeople()
    {
        var paragraph = new NotionBlock("p", "paragraph",
        [
            T("Varn es "), T("la ciudad ", bold: true), T("del faro", italic: true), T(", tirada "), T("1d20", code: true),
            T(". Ver "), T("Taberna del Ciervo", kind: NotionTextKind.PageMention), T(", según "),
            T("@Ilsa", kind: NotionTextKind.PersonMention), T(" el "), T("2026-11-02", kind: NotionTextKind.DateMention), T(".")
        ], []);

        Render(paragraph).Should().Be("Varn es **la ciudad** *del faro*, tirada `1d20`. Ver Taberna del Ciervo, según  el 2026-11-02.");
    }

    [Theory]
    [InlineData("# no es un encabezado", "\\# no es un encabezado")]
    [InlineData("> no es una cita", "\\> no es una cita")]
    [InlineData("- no es una lista", "\\- no es una lista")]
    [InlineData("12. no es una lista", "\\12. no es una lista")]
    [InlineData("--- no es frontmatter", "\\--- no es frontmatter")]
    [InlineData("```no es código", "\\```no es código")]
    [InlineData("Texto normal # con almohadilla", "Texto normal # con almohadilla")]
    public void TextThatWouldStartABlockIsEscaped(string notion, string markdown) =>
        Render(B("paragraph", notion)).Should().Be(markdown);

    [Fact]
    public void EscapingLooksAtNotionTextBeforeLorekeeperAddsMarkers()
    {
        Render(new NotionBlock("p", "paragraph", [T("Nota:", bold: true), T(" el faro")], [])).Should().Be("**Nota:** el faro");
        Render(new NotionBlock("p", "paragraph", [T("# Nota", bold: true)], [])).Should().Be("**\\# Nota**");
        Render(new NotionBlock("p", "paragraph", [T("Primera\n- segunda")], [])).Should().Be("Primera\n\\- segunda");
    }

    [Fact]
    public void APropertyNameNeverStartsABlock()
    {
        NotionPageRenderer.Render(
            [new NotionProperty("# PJ", new NotionChoiceValue("Varn")), new NotionProperty("- Notas", new NotionChoiceValue("faro"))], [], _ => null).Text
            .Should().Be("\\# PJ: Varn\n\\- Notas: faro");
    }

    [Fact]
    public void PropertiesComeFirstInOrdinalOrderWithTheirValues()
    {
        IReadOnlyList<NotionProperty> properties =
        [
            new("Sesión", new NotionNumberValue(4)),
            new("Estado", new NotionChoiceValue("Preparación")),
            new("Lugares", new NotionRelationValue(["faro", "muelle", "fuera"])),
            new("Fecha", new NotionDateValue("2026-10-12", "2026-10-13")),
            new("Etiquetas", new NotionChoicesValue(["puerto", "faro"])),
            new("Hecho", new NotionCheckboxValue(true)),
            new("Coste", new NotionNumberValue(1234.5m)),
            new("Resumen", new NotionTextValue([T("Cruzan el\npuente")])),
            new("Vacío", new NotionTextValue([])),
            new("Doble", new NotionIgnoredValue("formula")),
            new("Jugadores", new NotionIgnoredValue("people"))
        ];
        var titles = new Dictionary<string, string> { ["faro"] = "El Faro", ["muelle"] = "El Muelle Hundido" };

        var text = NotionPageRenderer.Render(properties, [B("paragraph", "Si suben al faro, se enciende.")], titles.GetValueOrDefault).Text;

        text.Should().Be(
            "Coste: 1234.5\nEstado: Preparación\nEtiquetas: puerto, faro\nFecha: 2026-10-12 → 2026-10-13\nHecho: Sí\n"
            + "Lugares: El Faro, El Muelle Hundido\nResumen: Cruzan el puente\nSesión: 4\n\nSi suben al faro, se enciende.");
    }

    [Fact]
    public void APropertyOnlyRowHasText()
    {
        NotionPageRenderer.Render([new NotionProperty("Estado", new NotionChoiceValue("Ocurrido"))], [], _ => null).Text
            .Should().Be("Estado: Ocurrido");
    }

    [Fact]
    public void AnEmptyPageRendersNoText()
    {
        NotionPageRenderer.Render([], [B("paragraph"), B("divider")], _ => null).Text.Should().Be("* * *");
        NotionPageRenderer.Render([], [B("paragraph"), B("child_page")], _ => null).Text.Should().BeEmpty();
    }

    [Fact]
    public void RenderingIsDeterministic()
    {
        var blocks = new[] { B("heading_1", "A"), B("paragraph", "b"), B("toggle", "c", B("paragraph", "d")) };

        Render(blocks).Should().Be(Render(blocks));
    }
}
