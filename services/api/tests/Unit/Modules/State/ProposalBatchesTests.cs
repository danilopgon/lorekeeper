using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.SearchSources;
using Api.Modules.State.Application.Proposing;
using Api.Modules.State.Domain;
using FluentAssertions;

namespace Unit.Modules.State;

public sealed class ProposalBatchesTests
{
    private const int Context = 4096;
    private static readonly ProposalSource Source = new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5, StateKnowledgeStatus.Occurred);

    [Fact]
    public void ANoteThatFitsIsOneRequestWithItsFragmentsNumberedInOrder()
    {
        var mirela = new KnownEntity(Guid.NewGuid(), StateEntityKind.Npc, "Mirela Vos", ["la posadera"]);

        var batch = ProposalBatches.Build([Chunk(1, "Uno."), Chunk(3, "Dos.")], Source, [mirela], ["estado", "ubicación"], Context).Should().ContainSingle().Subject;

        batch.Prompt.Instructions.Should().Be(ProposalPrompt.Instructions);
        batch.Prompt.MaxOutputTokens.Should().Be(1024);
        batch.Prompt.Turns.Should().ContainSingle().Which.Text.Should().Be(
            "Entidades conocidas:\n- Mirela Vos (npc; alias: la posadera)\nClaves usadas: estado, ubicación\n\n"
            + "Nota (sesión 5, estado occurred):\n[F1] Uno.\n[F2] Dos.\n");
        batch.Fragments.Select(fragment => fragment.StartLine).Should().Equal(1, 3);
    }

    [Fact]
    public void ALongNoteIsSplitBetweenChunksAndEachRequestNumbersFromOne()
    {
        var chunks = Enumerable.Range(1, 8).Select(line => Chunk(line, new string('a', 1_900))).ToList();

        var batches = ProposalBatches.Build(chunks, Source, [], [], Context);

        batches.Should().HaveCountGreaterThan(1);
        batches.SelectMany(batch => batch.Fragments).Select(fragment => fragment.ChunkId).Should().Equal(chunks.Select(chunk => chunk.ChunkId));
        batches.Should().AllSatisfy(batch =>
        {
            batch.Prompt.Turns[0].Text.Should().Contain("[F1] ");
            Characters(batch).Should().BeLessThanOrEqualTo(ProposalBatches.PromptCharacters(Context));
        });
    }

    [Fact]
    public void AnOversizedChunkIsCutAtLinesWithEachPiecesOwnRange()
    {
        var lines = Enumerable.Range(1, 200).Select(line => $"| fila {line} | {new string('x', 80)} |").ToList();
        var chunk = Chunk(10, string.Join('\n', lines));

        var fragments = ProposalBatches.Build([chunk], Source, [], [], Context).SelectMany(batch => batch.Fragments).ToList();

        fragments.Should().HaveCountGreaterThan(1);
        fragments.Should().AllSatisfy(fragment =>
        {
            fragment.ChunkId.Should().Be(chunk.ChunkId);
            fragment.Text.Split('\n').Should().Equal(lines[(fragment.StartLine - 10)..(fragment.EndLine - 10 + 1)]);
        });
        fragments[0].StartLine.Should().Be(10);
        fragments[^1].EndLine.Should().Be(209);
        fragments.Zip(fragments.Skip(1)).Should().OnlyContain(pair => pair.Second.StartLine == pair.First.EndLine + 1);
    }

    [Fact]
    public void ASingleLineTooLongForARequestIsCutAtSpacesAndKeepsItsLine()
    {
        var words = string.Join(' ', Enumerable.Range(0, 3_000).Select(index => $"palabra{index}"));

        var batches = ProposalBatches.Build([Chunk(7, $"corta\n{words}\nfinal")], Source, [], [], Context);

        var fragments = batches.SelectMany(batch => batch.Fragments).ToList();
        string.Join(' ', fragments.Where(fragment => fragment.StartLine == 8).Select(fragment => fragment.Text)).Should().Be(words);
        fragments[0].Should().Match<CitedFragment>(fragment => fragment.Text == "corta" && fragment.EndLine == 7);
        fragments[^1].Should().Match<CitedFragment>(fragment => fragment.Text == "final" && fragment.StartLine == 9 && fragment.EndLine == 9);
        batches.Should().AllSatisfy(batch => Characters(batch).Should().BeLessThanOrEqualTo(ProposalBatches.PromptCharacters(Context)));
    }

    [Fact]
    public void LongListsLeaveRoomForTheNoteByDroppingTheLeastMentioned()
    {
        var entities = Enumerable.Range(0, 50)
            .Select(index => new KnownEntity(Guid.NewGuid(), StateEntityKind.Npc, $"E{index:00} {new string('n', 110)}", [new string('a', 120)])).ToList();
        var keys = Enumerable.Range(0, 50).Select(index => $"{index:00}{new string('k', 58)}").ToList();

        var batch = ProposalBatches.Build([Chunk(1, new string('a', 2_000))], Source, entities, keys, Context).Should().ContainSingle().Subject;

        var message = batch.Prompt.Turns[0].Text;
        message.Should().Contain("E00").And.NotContain("E49").And.Contain("00k").And.NotContain("49k");
        Characters(batch).Should().BeLessThanOrEqualTo(ProposalBatches.PromptCharacters(Context));
        batch.OfferedEntities.Should().OnlyContain(entity => message.Contains(entity.Name)).And.HaveCountLessThan(50);
    }

    [Fact]
    public void AnEntityTooLongForTheListIsSkippedAndTheRestAreOffered()
    {
        var endless = new KnownEntity(Guid.NewGuid(), StateEntityKind.Npc, "Mirela", [.. Enumerable.Range(0, 30).Select(index => $"{index}{new string('a', 110)}")]);
        var bren = new KnownEntity(Guid.NewGuid(), StateEntityKind.Npc, "Bren", []);

        ProposalBatches.Build([Chunk(1, "Uno.")], Source, [endless, bren], [], Context)
            .Should().ContainSingle().Which.OfferedEntities.Should().Equal(bren);
    }

    [Fact]
    public void ALargerContextDoesNotMakeLargerRequests()
    {
        var chunks = Enumerable.Range(1, 8).Select(line => Chunk(line, new string('a', 1_900))).ToList();

        ProposalBatches.Build(chunks, Source, [], [], 131_072).Should().HaveSameCount(ProposalBatches.Build(chunks, Source, [], [], Context));
    }

    private static int Characters(ProposalBatch batch) => batch.Prompt.Instructions.Length + batch.Prompt.Turns[0].Text.Length;

    private static RetrievedChunk Chunk(int startLine, string text) => new(
        Guid.NewGuid(), Source.SourceId, Source.VersionId, "Sesión 5", KnowledgeStatusDto.Occurred, 5, ["Puerto"], startLine,
        startLine + text.Count(character => character == '\n'), text);
}
