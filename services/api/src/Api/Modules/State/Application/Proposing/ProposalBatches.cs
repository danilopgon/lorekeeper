using Api.Common.Ai;
using Api.Modules.Sources.Application.SearchSources;
using Api.Modules.State.Domain;

namespace Api.Modules.State.Application.Proposing;

/// <summary>One request of a run: its prompt, the fragments it numbers, <c>[F1]</c> being the first, and the entities it lists.</summary>
public sealed record ProposalBatch(ChatPrompt Prompt, IReadOnlyList<CitedFragment> Fragments, IReadOnlyList<KnownEntity> OfferedEntities);

/// <summary>
/// Splits a published version into prompts that fit the context (`05`, State proposals, Input). A chunk that fits is
/// never split; one too long for a batch on its own is cut at line boundaries into pieces with their own line range.
/// </summary>
public static class ProposalBatches
{
    /// <summary>
    /// A larger context does not make larger batches: a reply of <see cref="ProposalPrompt.MaxOutputTokens"/> holds
    /// about thirty proposals, and more text per request would cut more replies.
    /// </summary>
    public const int MaxContextTokens = 4096;

    private const int MarginTokens = 128;
    private const double CharactersPerToken = 2.5;

    /// <summary>The marker and line break around a fragment, with room for a number of four digits.</summary>
    private static readonly int FragmentOverhead = ProposalPrompt.FragmentLine(9999, "").Length;

    /// <summary>The characters a whole prompt may have: instructions, lists and fragments.</summary>
    public static int PromptCharacters(int contextTokens) =>
        (int)((Math.Min(contextTokens, MaxContextTokens) - ProposalPrompt.MaxOutputTokens - MarginTokens) * CharactersPerToken);

    public static IReadOnlyList<ProposalBatch> Build(
        IReadOnlyList<RetrievedChunk> chunks, ProposalSource source, IReadOnlyList<KnownEntity> entities, IReadOnlyList<string> keys, int contextTokens)
    {
        var budget = PromptCharacters(contextTokens);

        // The lists take at most a third of the prompt, so a campaign with long names still leaves room for the note.
        var offeredEntities = Fitting(entities, entity => ProposalPrompt.EntityLine(entity).Length, budget / 4);
        var offeredKeys = Fitting(keys, key => key.Length + 2, budget / 12);
        string Message(IEnumerable<string> fragments) =>
            ProposalPrompt.Message(offeredEntities, offeredKeys, source.SessionNumber, source.KnowledgeStatus, fragments);

        var room = budget - ProposalPrompt.Instructions.Length - Message([]).Length;
        return [.. Split(chunks, room).Select(fragments => new ProposalBatch(
            new ChatPrompt(ProposalPrompt.Instructions, [new ChatTurn(ChatSpeaker.User, Message(fragments.Select(fragment => fragment.Text)))])
            {
                MaxOutputTokens = ProposalPrompt.MaxOutputTokens
            },
            fragments,
            offeredEntities))];
    }

    /// <summary>The chunks in order, in groups whose numbered lines take at most <paramref name="room"/> characters.</summary>
    public static IReadOnlyList<IReadOnlyList<CitedFragment>> Split(IReadOnlyList<RetrievedChunk> chunks, int room)
    {
        var batches = new List<List<CitedFragment>>();
        var used = 0;
        foreach (var fragment in chunks.SelectMany(chunk => Pieces(chunk, room - FragmentOverhead)))
        {
            var length = fragment.Text.Length + FragmentOverhead;
            if (batches.Count == 0 || used + length > room)
            {
                batches.Add([]);
                used = 0;
            }

            batches[^1].Add(fragment);
            used += length;
        }

        return batches;
    }

    /// <summary>The items of a ranked list that fit in <paramref name="limit"/> characters, skipping one too long for what is left.</summary>
    private static List<T> Fitting<T>(IReadOnlyList<T> ranked, Func<T, int> length, int limit)
    {
        var fitting = new List<T>();
        foreach (var item in ranked)
        {
            if (length(item) <= limit)
            {
                limit -= length(item);
                fitting.Add(item);
            }
        }

        return fitting;
    }

    private static IEnumerable<CitedFragment> Pieces(RetrievedChunk chunk, int maxLength)
    {
        if (chunk.Text.Length <= maxLength)
        {
            yield return Fragment(chunk, chunk.StartLine, chunk.EndLine, chunk.Text);
            yield break;
        }

        var piece = new List<string>();
        var pieceLength = 0;
        var pieceStart = chunk.StartLine;
        foreach (var (index, line) in chunk.Text.Split('\n').Index())
        {
            var number = chunk.StartLine + index;
            if (piece.Count > 0 && pieceLength + line.Length + 1 > maxLength)
            {
                yield return Fragment(chunk, pieceStart, number - 1, string.Join('\n', piece));
                piece.Clear();
                pieceLength = 0;
            }

            if (line.Length >= maxLength)
            {
                foreach (var part in LineParts(line, maxLength))
                {
                    yield return Fragment(chunk, number, number, part);
                }

                continue;
            }

            if (piece.Count == 0)
            {
                pieceStart = number;
            }

            piece.Add(line);
            pieceLength += line.Length + 1;
        }

        if (piece.Count > 0)
        {
            yield return Fragment(chunk, pieceStart, pieceStart + piece.Count - 1, string.Join('\n', piece));
        }
    }

    /// <summary>A single line too long for a batch, cut at spaces, or at a character where a stretch has none.</summary>
    private static IEnumerable<string> LineParts(string line, int maxLength)
    {
        var rest = line;
        while (rest.Length > maxLength)
        {
            var space = rest.LastIndexOf(' ', maxLength - 1);
            var cut = space > 0 ? space : char.IsHighSurrogate(rest[maxLength - 1]) ? maxLength - 1 : maxLength;
            yield return rest[..cut];
            rest = rest[cut..].TrimStart();
        }

        if (rest.Length > 0)
        {
            yield return rest;
        }
    }

    private static CitedFragment Fragment(RetrievedChunk chunk, int startLine, int endLine, string text) =>
        new(chunk.ChunkId, chunk.SourceTitle, [.. chunk.HeadingPath], startLine, endLine, text);
}
