using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Api.Modules.Sources.Application.Notion;
using Api.Modules.Sources.Domain;
using Api.Modules.Sources.Domain.Chunking;
using Api.Modules.Sources.Infrastructure.Notion;
using FluentAssertions;
using Microsoft.Extensions.Options;
using static Integration.Modules.Sources.Notion.NotionWriter;

namespace Integration.Modules.Sources.Notion;

/// <summary>
/// The Notion adapter against the synthetic workspace (`06`, External integrations): a fresh seed of invented
/// pages under the test root, read back with the read-only integration and trashed afterwards.
/// </summary>
public sealed class NotionAdapterWorkspaceTests
{
    [NotionWorkspaceFact]
    public async Task ASeededTreeIsReadRenderedAndStableAcrossReads()
    {
        using var writer = NotionWorkspace.Writer();
        var seed = await writer.PageAsync(NotionWorkspace.RootPageId, $"Semilla {Guid.NewGuid():N}"[..17]);
        try
        {
            var ids = await SeedAsync(writer, seed);
            var reader = Reader();

            var first = await ReadAsync(reader, seed);
            var second = await ReadAsync(reader, seed);

            first.Incomplete.Should().BeFalse();
            first.UnreadableContainers.Should().BeEmpty();
            first.Pages.Select(page => page.Title).Should().BeEquivalentTo(
                "Separadores", "Ciudad", "Reglas", "Taberna", "Sótano", "El Faro", "El Muelle", "Sesión 3: El puente", "Plan del faro");
            first.Pages.Should().NotContain(page => page.Id == ids.Trashed, "a trashed page is not listed (spike, `06`)");
            first.Pages.Single(page => page.Title == "Sótano").ContainerId.Should().Be(ids.Tavern);

            var titles = first.Pages.ToDictionary(page => page.Id, page => page.Title);
            var renders = first.Pages.ToDictionary(page => page.Title, page => NotionPageRenderer.Render(page.Properties, page.Blocks!, titles.GetValueOrDefault));
            var again = second.Pages.ToDictionary(page => page.Title, page => NotionPageRenderer.Render(page.Properties, page.Blocks!, titles.GetValueOrDefault));
            renders.Keys.Should().AllSatisfy(title => Hash(renders[title].Text).Should().Be(Hash(again[title].Text), $"«{title}» must hash the same on every read"));

            MarkdownChunker.Chunk(renders["Separadores"].Text).Should().ContainSingle().Which.Text.Should().Contain("Entre separadores");

            var city = renders["Ciudad"];
            city.Text.Should().StartWith("# Ciudad de Varn\n\nVarn es un puerto de la **Cofradía del Ancla**.");
            city.Text.Should().Contain("Rumores\n\nEl farero vive.").And.Contain("Mapa del puerto").And.NotContain("https://");
            city.Unsupported.Should().Equal(new Dictionary<string, int> { ["embed"] = 1, ["equation"] = 1, ["image"] = 1 });
            renders["Reglas"].Text.Should().Contain("Regla de la casa: dados de ventaja.");

            var played = first.Pages.Single(page => page.Title == "Sesión 3: El puente");
            renders["Sesión 3: El puente"].Text.Should().Be("Estado: Ocurrido\nLugares: El Muelle\n\nEl puente se derrumbó.");
            NotionSourceMetadata.From(new NotionPage(played.Id, played.Title, false, played.Properties))
                .Should().Be(new NotionSourceMetadata("Sesión 3: El puente", KnowledgeStatus.Occurred, 3));
            renders["Plan del faro"].Text.Should().StartWith("Estado: Preparación\nLugares: El Faro, El Muelle\nSesión: 4\n\n");
        }
        finally
        {
            await writer.TrashAsync(seed);
        }
    }

    [NotionWorkspaceFact]
    public async Task ADatabaseIdIsNotAPageAndAMissingPageIsNotAccessible()
    {
        using var writer = NotionWorkspace.Writer();
        var seed = await writer.PageAsync(NotionWorkspace.RootPageId, "Semilla base");
        try
        {
            await writer.DatabaseAsync(seed, "Base", new JsonObject { ["Nombre"] = new JsonObject { ["title"] = new JsonObject() } });
            var database = (await writer.ChildIdsAsync(seed)).Single();
            var reader = Reader();

            (await reader.GetPageAsync(database, CancellationToken.None)).Error.Should().Be(NotionErrors.NotAPage);
            (await reader.GetPageAsync("00000000-0000-4000-8000-000000000000", CancellationToken.None)).Error.Should().Be(NotionErrors.NotAccessible);
        }
        finally
        {
            await writer.TrashAsync(seed);
        }
    }

    private sealed record SeedIds(string Tavern, string Trashed);

    private static async Task<SeedIds> SeedAsync(NotionWriter writer, string seed)
    {
        await writer.PageAsync(seed, "Separadores", Block("divider", new JsonObject()), Paragraph("Entre separadores"), Block("divider", new JsonObject()));

        var city = await writer.PageAsync(seed, "Ciudad",
            Rich("heading_1", "Ciudad de Varn"),
            Block("paragraph", new JsonObject { ["rich_text"] = new JsonArray(Text("Varn es un puerto de la "), Text("Cofradía del Ancla", bold: true), Text(".")) }),
            Rich("toggle", "Rumores", new JsonArray(Paragraph("El farero vive."))),
            Block("synced_block", new JsonObject { ["synced_from"] = null, ["children"] = new JsonArray(Paragraph("Regla de la casa: dados de ventaja.")) }),
            Block("image", new JsonObject
            {
                ["type"] = "external",
                ["external"] = new JsonObject { ["url"] = "https://example.com/mapa.png" },
                ["caption"] = new JsonArray(Text("Mapa del puerto"))
            }),
            Block("equation", new JsonObject { ["expression"] = "e^{i\\pi} + 1 = 0" }),
            Block("embed", new JsonObject { ["url"] = "https://example.com/" }));
        var original = (await writer.ChildIdsAsync(city))[3];
        await writer.PageAsync(seed, "Reglas",
            Block("synced_block", new JsonObject { ["synced_from"] = new JsonObject { ["type"] = "block_id", ["block_id"] = original } }));

        var tavern = await writer.PageAsync(city, "Taberna", Paragraph("La tabernera se llama Oda."));
        await writer.PageAsync(tavern, "Sótano", Paragraph("Un pasadizo lleva al muelle."));

        var places = await writer.DatabaseAsync(seed, "Lugares", new JsonObject { ["Nombre"] = new JsonObject { ["title"] = new JsonObject() } });
        var lighthouse = await writer.RowAsync(places, Title("El Faro"));
        var harbour = await writer.RowAsync(places, Title("El Muelle"));

        var sessions = await writer.DatabaseAsync(seed, "Sesiones", new JsonObject
        {
            ["Nombre"] = new JsonObject { ["title"] = new JsonObject() },
            ["Estado"] = new JsonObject { ["select"] = new JsonObject { ["options"] = new JsonArray(Option("Preparación"), Option("Ocurrido")) } },
            ["Sesión"] = new JsonObject { ["number"] = new JsonObject() },
            ["Lugares"] = new JsonObject { ["relation"] = new JsonObject { ["data_source_id"] = places, ["type"] = "single_property", ["single_property"] = new JsonObject() } }
        });
        var played = Title("Sesión 3: El puente");
        played["Estado"] = new JsonObject { ["select"] = new JsonObject { ["name"] = "Ocurrido" } };
        played["Lugares"] = Relation(harbour);
        await writer.RowAsync(sessions, played, Paragraph("El puente se derrumbó."));
        var plan = Title("Plan del faro");
        plan["Estado"] = new JsonObject { ["select"] = new JsonObject { ["name"] = "Preparación" } };
        plan["Sesión"] = new JsonObject { ["number"] = 4 };
        plan["Lugares"] = Relation(lighthouse, harbour);
        await writer.RowAsync(sessions, plan, Paragraph("Si suben al faro, se enciende."));

        var trashed = await writer.PageAsync(seed, "Borrada", Paragraph("No debe leerse."));
        await writer.TrashAsync(trashed);
        return new SeedIds(tavern, trashed);
    }

    private static JsonObject Title(string title) => new() { ["Nombre"] = new JsonObject { ["title"] = new JsonArray(Text(title)) } };

    private static JsonObject Option(string name) => new() { ["name"] = name };

    private static JsonObject Relation(params string[] pageIds) =>
        new() { ["relation"] = new JsonArray([.. pageIds.Select(id => (JsonNode)new JsonObject { ["id"] = id })]) };

    private static NotionApiClient Reader()
    {
        var options = Options.Create(NotionWorkspace.ReadOptions());
        var http = new HttpClient { BaseAddress = NotionApiClient.BaseAddress, Timeout = Timeout.InfiniteTimeSpan };
        return new NotionApiClient(http, options, new NotionRateGate(options, TimeProvider.System), TimeProvider.System);
    }

    private sealed record ReadTree(NotionTree Tree, IReadOnlyList<NotionReadPage> Pages)
    {
        public bool Incomplete => Tree.Incomplete;
        public IReadOnlySet<string> UnreadableContainers => Tree.UnreadableContainers;
    }

    private static async Task<ReadTree> ReadAsync(INotionReader reader, string rootId)
    {
        var pages = new List<NotionReadPage>();
        var tree = await new NotionTreeReader(reader).ReadAsync(rootId, 500, (page, _, _) =>
        {
            pages.Add(page);
            return Task.CompletedTask;
        }, CancellationToken.None);
        return new ReadTree(tree.Value, pages);
    }

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
