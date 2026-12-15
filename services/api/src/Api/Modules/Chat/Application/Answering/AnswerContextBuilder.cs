using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Api.Common.Ai;
using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.SearchSources;

namespace Api.Modules.Chat.Application.Answering;

/// <summary>An earlier completed turn of the thread, as it enters the next prompt.</summary>
public sealed record EarlierTurn(string Question, string Answer);

/// <summary>
/// An accepted fact of the campaign's state as evidence (`05`, Accepted facts in Chat). <paramref name="Source"/> is the
/// fragment it was accepted from, as the fact keeps it, with the fact's own session and status; <paramref name="DecidedAt"/>
/// is when the GM last accepted, corrected or confirmed it.
/// </summary>
public sealed record FactEvidence(Guid FactId, string Entity, string Key, string Value, bool Edited, DateTimeOffset DecidedAt, RetrievedChunk Source);

/// <summary>The context budget of `05` (Grounded answers); the defaults are the development values.</summary>
public sealed record AnswerContextOptions
{
    public int ContextTokens { get; init; } = 4096;
    public int OutputTokens { get; init; } = 512;
    public int MarginTokens { get; init; } = 128;
    public double CharactersPerToken { get; init; } = 2.5;
    public int EarlierTurns { get; init; } = 2;
    public int EarlierCharacters { get; init; } = 1000;
    public int Facts { get; init; } = 12;

    public int InputTokens => ContextTokens - OutputTokens - MarginTokens;

    /// <summary>The most that accepted facts may take of the input, so they never crowd out the notes.</summary>
    public int FactTokens => InputTokens / 6;
}

/// <summary>A fragment as the prompt numbers it. <see cref="Cut"/> marks a top fragment cut to fit, with its own end line and text.</summary>
public sealed record PackedFragment(int Number, RetrievedChunk Chunk, int EndLine, string Text, bool Cut)
{
    /// <summary>Set when this is an accepted fact instead of a fragment of the notes; <see cref="Chunk"/> is then its source.</summary>
    public FactEvidence? Fact { get; init; }

    /// <summary>The numbers of the facts this fragment is newer than: it may tell of a change the state does not hold yet.</summary>
    public IReadOnlyList<int> NewerThan { get; init; } = [];
}

public sealed record AnswerContext(ChatPrompt Prompt, IReadOnlyList<PackedFragment> Fragments, int EarlierTurns, int EstimatedTokens);

/// <summary>
/// Builds the answer prompt within the context budget (`05`, Grounded answers): instructions, the question, up to two
/// earlier turns and the evidence in rank order. Earlier turns give way before evidence, oldest first; the top fragment
/// always enters, cut at a whole line if it alone does not fit; any other fragment enters only whole. Accepted facts
/// have the first numbers and their own share of the budget.
/// </summary>
public static partial class AnswerContextBuilder
{
    public static AnswerContext Build(
        string question, IReadOnlyList<EarlierTurn> earlier, IReadOnlyList<RetrievedChunk> evidence, AnswerContextOptions options,
        IReadOnlyList<FactEvidence>? facts = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);

        var accepted = PackFacts(facts ?? [], options);
        // Chosen from all the evidence, before packing: the rules take part in the budget that decides what fits.
        var instructions = AnswerPrompt.For(
            accepted.Count > 0,
            evidence.Any(chunk => FactsBefore(chunk, accepted).Count > 0));
        var fixedTokens = Estimate(instructions, options) + Estimate(QuestionMessage("", accepted, question.Trim()), options);
        var turns = LastTurns(earlier, options);
        PackedFragment Whole(int number, RetrievedChunk chunk) =>
            new(number, chunk, chunk.EndLine, chunk.Text, false) { NewerThan = FactsBefore(chunk, accepted) };
        int TurnTokens() => turns.Sum(turn => Estimate(turn.Question, options) + Estimate(turn.Answer, options));

        var fragments = new List<PackedFragment>();
        if (evidence.Count > 0)
        {
            var first = accepted.Count + 1;
            var top = Whole(first, evidence[0]);
            while (turns.Count > 0 && fixedTokens + TurnTokens() + Estimate(Format(top), options) > options.InputTokens)
            {
                turns.RemoveAt(0);
            }

            fragments.Add(fixedTokens + Estimate(Format(top), options) > options.InputTokens
                ? CutToFit(top, options.InputTokens - fixedTokens, options)
                : top);

            var evidenceTokens = Estimate(Format(fragments[0]), options);
            foreach (var chunk in evidence.Skip(1))
            {
                var candidate = Whole(accepted.Count + fragments.Count + 1, chunk);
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

        IReadOnlyList<PackedFragment> numbered = [.. accepted, .. fragments];
        List<ChatTurn> messages =
        [
            .. turns.SelectMany(turn => new[] { new ChatTurn(ChatSpeaker.User, turn.Question), new ChatTurn(ChatSpeaker.Assistant, turn.Answer) }),
            new ChatTurn(ChatSpeaker.User, QuestionMessage(string.Concat(fragments.Select(Format)), accepted, question.Trim()))
        ];
        var prompt = new ChatPrompt(instructions, messages) { MaxOutputTokens = options.OutputTokens };
        var estimated = Estimate(prompt.Instructions, options) + messages.Sum(message => Estimate(message.Text, options));
        return new AnswerContext(prompt, numbered, turns.Count, estimated);
    }

    /// <summary>Tokens estimated from characters, rounded up; it overcounts Spanish with markup (`05`).</summary>
    public static int Estimate(string text, AnswerContextOptions options) => (int)Math.Ceiling(text.Length / options.CharactersPerToken);

    /// <summary>
    /// One evidence block. Its text is data: an opening or closing <c>fragmento</c> or <c>dato</c> tag inside it is escaped so it
    /// cannot end the fence, and attribute values have quotes, angle brackets and line breaks escaped (`05`).
    /// </summary>
    public static string Format(PackedFragment fragment)
    {
        var chunk = fragment.Chunk;
        var session = chunk.SessionNumber is { } number ? string.Create(CultureInfo.InvariantCulture, $" sesion=\"{number}\"") : "";
        if (fragment.Fact is { } fact)
        {
            return new StringBuilder()
                .Append(CultureInfo.InvariantCulture, $"<dato id=\"F{fragment.Number}\" entidad=\"{Attribute(fact.Entity)}\" clave=\"{Attribute(fact.Key)}\" estado=\"canon\"{session}>")
                .Append(FenceTag().Replace(fragment.Text.ReplaceLineEndings(" "), "&lt;$1"))
                .Append("</dato>\n")
                .ToString();
        }

        var newer = fragment.NewerThan.Count > 0 ? $" posterior_a=\"{string.Join(' ', fragment.NewerThan.Select(number => $"F{number}"))}\"" : "";
        return new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"<fragmento id=\"F{fragment.Number}\" fuente=\"{Attribute(chunk.SourceTitle)}\" estado=\"{StatusLabel(chunk.KnowledgeStatus)}\"{session}{newer}>\n")
            .Append(FenceTag().Replace(fragment.Text.Trim(), "&lt;$1"))
            .Append("\n</fragmento>\n")
            .ToString();
    }

    /// <summary>Facts go last, beside the question: before the fragments, the model let a note outweigh them (`05`, Accepted facts in Chat).</summary>
    private static string QuestionMessage(string fragments, IReadOnlyList<PackedFragment> facts, string question) =>
        $"Fragmentos:\n{fragments}{(facts.Count > 0 ? $"\nDatos decididos por el director:\n{string.Concat(facts.Select(Format))}" : "")}\nPregunta: {question}";

    /// <summary>
    /// The server decides what is newer because the model does it poorly (`05`, Accepted facts in Chat): a played note of a
    /// later session, or canon without a session, such as a resolution, published after the GM last decided the fact.
    /// </summary>
    private static List<int> FactsBefore(RetrievedChunk chunk, IReadOnlyList<PackedFragment> facts)
    {
        Func<FactEvidence, bool> isOlder = chunk switch
        {
            { KnowledgeStatus: KnowledgeStatusDto.Occurred or KnowledgeStatusDto.Canon, SessionNumber: { } session } => fact => fact.Source.SessionNumber < session,
            { KnowledgeStatus: KnowledgeStatusDto.Canon } => fact => fact.DecidedAt < chunk.PublishedAt,
            _ => _ => false
        };
        return [.. facts.Where(packed => isOlder(packed.Fact!)).Select(packed => packed.Number)];
    }

    /// <summary>The first facts that fit their share, numbered from 1; one that does not fit is left out.</summary>
    private static List<PackedFragment> PackFacts(IReadOnlyList<FactEvidence> facts, AnswerContextOptions options)
    {
        var packed = new List<PackedFragment>();
        var tokens = 0;
        foreach (var fact in facts)
        {
            var candidate = new PackedFragment(packed.Count + 1, fact.Source, fact.Source.EndLine, fact.Value, false) { Fact = fact };
            var cost = Estimate(Format(candidate), options);
            if (packed.Count < options.Facts && tokens + cost <= options.FactTokens)
            {
                packed.Add(candidate);
                tokens += cost;
            }
        }

        return packed;
    }

    /// <summary>The first lines of the chunk that fit; always at least its first line, so the top fragment is never empty.</summary>
    private static PackedFragment CutToFit(PackedFragment whole, int tokens, AnswerContextOptions options)
    {
        var chunk = whole.Chunk;
        bool Fits(string text) => Estimate(Format(whole with { Text = text }), options) <= tokens;

        var lines = chunk.Text.Split('\n');
        var kept = 0;
        while (kept < lines.Length && Fits(string.Join('\n', lines[..(kept + 1)])))
        {
            kept++;
        }

        if (kept > 0)
        {
            return whole with { EndLine = chunk.StartLine + kept - 1, Text = string.Join('\n', lines[..kept]), Cut = kept < lines.Length };
        }

        // Not even the first line fits, as with a long paragraph without line breaks: keep its first words that fit,
        // cut at a space, or at a character when there is no space; its locator is that first line.
        var line = lines[0];
        var length = FitLength(line, Fits);
        var space = line.LastIndexOf(' ', Math.Max(0, length - 1), length);
        var text = (space > 0 ? line[..space] : line[..length]).TrimEnd();
        return whole with { EndLine = chunk.StartLine, Text = text, Cut = true };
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

    [GeneratedRegex(@"<(/?(?:fragmento|dato))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FenceTag();

    [GeneratedRegex(@"\s?\[[0-9]+\]")]
    private static partial Regex Marker();
}
