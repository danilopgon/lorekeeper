using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Api.Common.Ai;
using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.SearchSources;

namespace Api.Modules.Chat.Application.Answering;

/// <summary>An earlier completed turn of the thread, as it enters the next prompt.</summary>
public sealed record EarlierTurn(string Question, string Answer);

/// <summary>The context budget of `05` (Grounded answers); the defaults are the development values.</summary>
public sealed record AnswerContextOptions
{
    public int ContextTokens { get; init; } = 4096;
    public int OutputTokens { get; init; } = 512;
    public int MarginTokens { get; init; } = 128;
    public double CharactersPerToken { get; init; } = 2.5;
    public int EarlierTurns { get; init; } = 2;
    public int EarlierCharacters { get; init; } = 1000;

    public int InputTokens => ContextTokens - OutputTokens - MarginTokens;
}

/// <summary>A fragment as the prompt numbers it. <see cref="Cut"/> marks a top fragment cut to fit, with its own end line and text.</summary>
public sealed record PackedFragment(int Number, RetrievedChunk Chunk, int EndLine, string Text, bool Cut);

public sealed record AnswerContext(ChatPrompt Prompt, IReadOnlyList<PackedFragment> Fragments, int EarlierTurns, int EstimatedTokens);

/// <summary>
/// Builds the answer prompt within the context budget (`05`, Grounded answers): instructions, the question, up to two
/// earlier turns and the evidence in rank order. Earlier turns give way before evidence, oldest first; the top fragment
/// always enters, cut at a whole line if it alone does not fit; any other fragment enters only whole.
/// </summary>
public static partial class AnswerContextBuilder
{
    public static AnswerContext Build(
        string question, IReadOnlyList<EarlierTurn> earlier, IReadOnlyList<RetrievedChunk> evidence, AnswerContextOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);

        var fixedTokens = Estimate(AnswerPrompt.Instructions, options) + Estimate(QuestionMessage("", question.Trim()), options);
        var turns = LastTurns(earlier, options);
        int TurnTokens() => turns.Sum(turn => Estimate(turn.Question, options) + Estimate(turn.Answer, options));

        var fragments = new List<PackedFragment>();
        if (evidence.Count > 0)
        {
            var top = Whole(1, evidence[0]);
            while (turns.Count > 0 && fixedTokens + TurnTokens() + Estimate(Format(top), options) > options.InputTokens)
            {
                turns.RemoveAt(0);
            }

            fragments.Add(fixedTokens + Estimate(Format(top), options) > options.InputTokens
                ? CutToFit(evidence[0], options.InputTokens - fixedTokens, options)
                : top);

            var evidenceTokens = Estimate(Format(fragments[0]), options);
            foreach (var chunk in evidence.Skip(1))
            {
                var candidate = Whole(fragments.Count + 1, chunk);
                var cost = Estimate(Format(candidate), options);

                // Earlier turns give way, oldest first, before a fragment is left out (`05`).
                while (turns.Count > 0 && fixedTokens + TurnTokens() + evidenceTokens + cost > options.InputTokens
                       && fixedTokens + evidenceTokens + cost <= options.InputTokens)
                {
                    turns.RemoveAt(0);
                }

                if (fixedTokens + TurnTokens() + evidenceTokens + cost <= options.InputTokens)
                {
                    fragments.Add(candidate);
                    evidenceTokens += cost;
                }
            }
        }
        else
        {
            // Without evidence the earlier turns still must fit; they give way oldest first.
            while (turns.Count > 0 && fixedTokens + TurnTokens() > options.InputTokens)
            {
                turns.RemoveAt(0);
            }
        }

        List<ChatTurn> messages =
        [
            .. turns.SelectMany(turn => new[] { new ChatTurn(ChatSpeaker.User, turn.Question), new ChatTurn(ChatSpeaker.Assistant, turn.Answer) }),
            new ChatTurn(ChatSpeaker.User, QuestionMessage(string.Concat(fragments.Select(Format)), question.Trim()))
        ];
        var prompt = new ChatPrompt(AnswerPrompt.Instructions, messages) { MaxOutputTokens = options.OutputTokens };
        var estimated = Estimate(prompt.Instructions, options) + messages.Sum(message => Estimate(message.Text, options));
        return new AnswerContext(prompt, fragments, turns.Count, estimated);
    }

    /// <summary>Tokens estimated from characters, rounded up; it overcounts Spanish with markup (`05`).</summary>
    public static int Estimate(string text, AnswerContextOptions options) => (int)Math.Ceiling(text.Length / options.CharactersPerToken);

    /// <summary>
    /// One evidence block. Fragment text is data: an opening or closing <c>fragmento</c> tag inside it is escaped so it
    /// cannot end the fence, and attribute values have quotes, angle brackets and line breaks escaped (`05`).
    /// </summary>
    public static string Format(PackedFragment fragment)
    {
        var chunk = fragment.Chunk;
        var session = chunk.SessionNumber is { } number ? string.Create(CultureInfo.InvariantCulture, $" sesion=\"{number}\"") : "";
        return new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"<fragmento id=\"F{fragment.Number}\" fuente=\"{Attribute(chunk.SourceTitle)}\" estado=\"{StatusLabel(chunk.KnowledgeStatus)}\"{session}>\n")
            .Append(FenceTag().Replace(fragment.Text.Trim(), "&lt;$1"))
            .Append("\n</fragmento>\n")
            .ToString();
    }

    private static string QuestionMessage(string fragments, string question) => $"Fragmentos:\n{fragments}\nPregunta: {question}";

    private static PackedFragment Whole(int number, RetrievedChunk chunk) => new(number, chunk, chunk.EndLine, chunk.Text, false);

    /// <summary>The first lines of the chunk that fit; always at least its first line, so the top fragment is never empty.</summary>
    private static PackedFragment CutToFit(RetrievedChunk chunk, int tokens, AnswerContextOptions options)
    {
        bool Fits(string text) => Estimate(Format(new PackedFragment(1, chunk, 0, text, true)), options) <= tokens;

        var lines = chunk.Text.Split('\n');
        var kept = 0;
        while (kept < lines.Length && Fits(string.Join('\n', lines[..(kept + 1)])))
        {
            kept++;
        }

        if (kept > 0)
        {
            return new PackedFragment(1, chunk, chunk.StartLine + kept - 1, string.Join('\n', lines[..kept]), kept < lines.Length);
        }

        // Not even the first line fits, as with a long paragraph without line breaks: keep its first words that fit,
        // cut at a space, or at a character when there is no space; its locator is that first line.
        var line = lines[0];
        var length = FitLength(line, Fits);
        var space = line.LastIndexOf(' ', Math.Max(0, length - 1), length);
        var text = (space > 0 ? line[..space] : line[..length]).TrimEnd();
        return new PackedFragment(1, chunk, chunk.StartLine, text, true);
    }

    /// <summary>The longest prefix of <paramref name="line"/> that fits, by binary search.</summary>
    private static int FitLength(string line, Func<string, bool> fits)
    {
        int low = 0, high = line.Length;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (fits(line[..middle]))
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        return low;
    }

    /// <summary>The last completed turns, oldest first, with citation markers removed, within the character limit.</summary>
    private static List<EarlierTurn> LastTurns(IReadOnlyList<EarlierTurn> earlier, AnswerContextOptions options)
    {
        var turns = new List<EarlierTurn>();
        var characters = 0;
        foreach (var turn in earlier.Reverse().Take(options.EarlierTurns))
        {
            var answer = Marker().Replace(turn.Answer, "").Trim();
            var length = turn.Question.Length + answer.Length;
            if (characters + length > options.EarlierCharacters)
            {
                break;
            }

            turns.Insert(0, turn with { Answer = answer });
            characters += length;
        }

        return turns;
    }

    private static string Attribute(string value) =>
        value.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .ReplaceLineEndings(" ");

    private static string StatusLabel(KnowledgeStatusDto status) => status switch
    {
        KnowledgeStatusDto.Preparation => "preparación",
        KnowledgeStatusDto.Occurred => "ocurrido",
        KnowledgeStatusDto.Canon => "canon",
        _ => "desconocido"
    };

    [GeneratedRegex(@"<(/?fragmento)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FenceTag();

    [GeneratedRegex(@"\s?\[[0-9]+\]")]
    private static partial Regex Marker();
}
