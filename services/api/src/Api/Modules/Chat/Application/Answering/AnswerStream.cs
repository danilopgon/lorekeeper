using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Api.Modules.Chat.Domain;
using Api.Modules.Sources.Application;

namespace Api.Modules.Chat.Application.Answering;

/// <summary>A fragment the answer cites (with its citation number) or, under a limitation, one of the closest it did not.</summary>
public sealed record AnswerCitation(int? Number, ChatCitationRole Role, PackedFragment Fragment);

public abstract record AnswerEvent;

/// <summary>Sent before the first <see cref="AnswerTextEvent"/> that shows its number, and for closest fragments at the end.</summary>
public sealed record AnswerCitationEvent(AnswerCitation Citation) : AnswerEvent;

/// <summary>One or more whole sentences, markers already renumbered.</summary>
public sealed record AnswerTextEvent(string Text) : AnswerEvent;

public sealed record AnswerOutcome(
    string Answer,
    ChatGrounding Grounding,
    IReadOnlyList<int> Contradiction,
    IReadOnlyList<AnswerCitation> Citations,
    int DroppedMarkers,
    int RemovedSentences);

/// <summary>
/// Turns the model's streamed reply into what the operator may see (`05`, Grounded answers): it holds back each
/// sentence until it ends, drops markers outside the evidence, renumbers the rest by first appearance and removes
/// every sentence without a valid marker, except the limitation phrase as the first sentence. A cited sentence that
/// opens with <see cref="ContradictionPhrase"/> marks a contradiction with its citations.
/// </summary>
public sealed class AnswerStream(IReadOnlyList<PackedFragment> fragments)
{
    private readonly Dictionary<int, PackedFragment> _byNumber = fragments.ToDictionary(fragment => fragment.Number);

    public const string LimitationPhrase = "Las notas no lo dicen.";
    public const int MaxClosestFragments = 3;
    public const string ContradictionPhrase = "las notas se contradicen";

    /// <summary>List and emphasis signs, and a list number, that may open a marking sentence (`05`, Contradiction marking).</summary>
    private static readonly Regex LeadingSigns = new(@"^(?:\s|[-*+•_#>]|[0-9]+\.)*", RegexOptions.CultureInvariant);

    /// <summary>A marker with the whitespace before it; only ASCII digits make one (`05`).</summary>
    private static readonly Regex Marker = new(@"(?<space>\s*)\[F(?<number>[0-9]+)\]", RegexOptions.CultureInvariant);
    private static readonly Regex BareMarker = new(@"\[F[0-9]+\]", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> Abbreviations = new(StringComparer.Ordinal) { "Sr", "Sra", "Srta", "Dr", "Dra", "Ud", "Uds", "ej" };

    private readonly StringBuilder _pending = new();
    private readonly StringBuilder _answer = new();
    private readonly Dictionary<int, int> _numbers = [];
    private readonly List<AnswerCitation> _cited = [];
    private readonly List<int> _contradiction = [];
    private bool _sawFirstSentence;
    private bool _limitation;
    private bool _completed;
    private int _droppedMarkers;
    private int _removedSentences;

    /// <summary>The text shown so far: what a streaming turn stores as its answer.</summary>
    public string Answer => _answer.ToString();

    public IReadOnlyList<AnswerEvent> Push(string delta)
    {
        if (_completed)
        {
            throw new InvalidOperationException("The answer stream has already completed.");
        }

        _pending.Append(delta);
        return Drain(final: false);
    }

    /// <summary>Ends the reply: the rest is the last sentence. Returns its events and the turn's outcome.</summary>
    public (IReadOnlyList<AnswerEvent> Events, AnswerOutcome Outcome) Complete()
    {
        if (_completed)
        {
            throw new InvalidOperationException("The answer stream has already completed.");
        }

        var events = Drain(final: true).ToList();
        _completed = true;

        if (_cited.Count == 0)
        {
            _limitation = true;
            if (_answer.Length == 0)
            {
                events.Add(Emit(LimitationPhrase));
            }
        }

        List<AnswerCitation> citations = [.. _cited];
        if (_limitation)
        {
            var cited = _cited.Select(citation => citation.Fragment.Number).ToHashSet();
            foreach (var fragment in fragments.Where(fragment => fragment.Fact is null && !cited.Contains(fragment.Number)).Take(MaxClosestFragments))
            {
                var closest = new AnswerCitation(null, ChatCitationRole.Closest, fragment);
                citations.Add(closest);
                events.Add(new AnswerCitationEvent(closest));
            }
        }

        var outcome = new AnswerOutcome(
            Answer,
            _limitation ? ChatGrounding.Limitation : ChatGrounding.Cited,
            _limitation ? [] : [.. _contradiction],
            citations,
            _droppedMarkers,
            _removedSentences);
        return (events, outcome);
    }

    private List<AnswerEvent> Drain(bool final)
    {
        var events = new List<AnswerEvent>();
        while (NextSentence(_pending.ToString(), final) is { } length)
        {
            var sentence = _pending.ToString(0, length);
            _pending.Remove(0, length);
            Accept(sentence, events);
        }

        return events;
    }

    private void Accept(string sentence, List<AnswerEvent> events)
    {
        if (string.IsNullOrWhiteSpace(sentence))
        {
            return;
        }

        var first = !_sawFirstSentence;
        _sawFirstSentence = true;
        if (first && WithoutMarkers(sentence).Trim() == LimitationPhrase)
        {
            _limitation = true;
        }

        // One pass: a marker in the evidence is renumbered, any other is dropped with the space before it.
        var newCitations = new List<AnswerCitation>();
        var sentenceNumbers = new List<int>();
        var validMarkers = 0;
        var text = Marker.Replace(sentence, match =>
        {
            if (EvidenceNumber(match.Groups["number"].Value) is { } number)
            {
                if (!_numbers.TryGetValue(number, out var citationNumber))
                {
                    citationNumber = _numbers[number] = _numbers.Count + 1;
                    var citation = new AnswerCitation(citationNumber, ChatCitationRole.Cited, _byNumber[number]);
                    _cited.Add(citation);
                    newCitations.Add(citation);
                }

                validMarkers++;
                sentenceNumbers.Add(citationNumber);
                return string.Create(CultureInfo.InvariantCulture, $"{match.Groups["space"].Value}[{citationNumber}]");
            }

            _droppedMarkers++;
            var end = match.Index + match.Length;
            return end < sentence.Length && sentence[end] == '[' ? match.Groups["space"].Value : "";
        });

        // Dropping a marker can join text into a new one ("[F[F99]1]"): it was never checked, so it goes too.
        while (Marker.IsMatch(text))
        {
            text = Marker.Replace(text, _ =>
            {
                _droppedMarkers++;
                return "";
            });
        }

        var keptUncited = first && _limitation && text.Trim() == LimitationPhrase;
        if (validMarkers == 0 && !keptUncited)
        {
            _removedSentences++;
            return;
        }

        var conflicting = Conflicting(sentenceNumbers.Distinct());
        if (conflicting.Count > 0 && MarksContradiction(WithoutMarkers(sentence)))
        {
            _contradiction.AddRange(conflicting.Where(number => !_contradiction.Contains(number)));
        }

        events.AddRange(newCitations.Select(citation => new AnswerCitationEvent(citation)));
        events.Add(Emit(text));
    }

    /// <summary>
    /// The citation numbers that can be in conflict, or none when they cannot make a contradiction (`03`): beside
    /// fragments that are not preparation, preparation does not count (an unplayed plan is not a contradiction), and
    /// canon against other statuses supersedes them, so canon needs another canon fragment. An accepted fact is canon
    /// up to its session: a played fragment of a later session is newer than the fact, and one of the same session or an
    /// earlier one is superseded by it, so neither contradicts it (`05`, Accepted facts in Chat).
    /// </summary>
    private List<int> Conflicting(IEnumerable<int> citationNumbers)
    {
        var cited = citationNumbers
            .Select(number => (Number: number, _cited[number - 1].Fragment))
            .Select(citation => (
                citation.Number,
                IsFact: citation.Fragment.Fact is not null,
                Session: citation.Fragment.Chunk.SessionNumber,
                Status: citation.Fragment.Fact is null ? citation.Fragment.Chunk.KnowledgeStatus : KnowledgeStatusDto.Canon))
            .ToList();
        var played = cited.Where(citation => citation.Status != KnowledgeStatusDto.Preparation).ToList();
        var latestPlayed = played
            .Where(citation => !citation.IsFact && citation.Status is KnowledgeStatusDto.Occurred or KnowledgeStatusDto.Canon)
            .Max(citation => citation.Session);
        played.RemoveAll(citation => citation.IsFact && citation.Session < latestPlayed);
        var latestFact = played.Where(citation => citation.IsFact).Max(citation => citation.Session);
        played.RemoveAll(citation => !citation.IsFact && citation.Session <= latestFact);
        var candidates = played.Count > 0 ? played : cited;
        var canon = candidates.Where(citation => citation.Status == KnowledgeStatusDto.Canon).ToList();
        var conflicting = canon.Count > 0 ? canon : candidates;
        return conflicting.Count >= 2 ? [.. conflicting.Select(citation => citation.Number)] : [];
    }

    /// <summary>
    /// True when the sentence opens with the contradiction phrase, after leading list and emphasis signs, compared
    /// case- and accent-insensitively and followed by the end or a character that is not a letter (`05`).
    /// </summary>
    internal static bool MarksContradiction(string sentence)
    {
        var text = WithoutAccents(sentence[LeadingSigns.Match(sentence).Length..]);
        return text.StartsWith(ContradictionPhrase, StringComparison.OrdinalIgnoreCase)
            && (text.Length == ContradictionPhrase.Length || !char.IsLetter(text[ContradictionPhrase.Length]));
    }

    private static string WithoutAccents(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(character);
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    private static string WithoutMarkers(string text) => Marker.Replace(text, "");

    private AnswerTextEvent Emit(string text)
    {
        if (_answer.Length == 0)
        {
            text = text.TrimStart();
        }

        _answer.Append(text);
        return new AnswerTextEvent(text);
    }

    /// <summary>The fragment number of a marker's ASCII digits, or null when no fragment of the turn has it.</summary>
    private int? EvidenceNumber(string digits) =>
        digits.Length <= 9
        && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
        && _byNumber.ContainsKey(number)
            ? number
            : null;

    /// <summary>
    /// The length of the first whole sentence in <paramref name="text"/>, or null while it may still go on. A sentence
    /// ends at <c>.</c>, <c>!</c>, <c>?</c> or a line break followed by markers, whitespace and an uppercase letter,
    /// <c>¿</c>, <c>¡</c> or the end of the reply; a line break also ends one before a list item (a bullet or a
    /// digit). Markers after the stop belong to that sentence, unless the text after them does not start a new one:
    /// then they open the next. Whitespace before a sentence is part of it, so line breaks between sentences are kept.
    /// </summary>
    internal static int? NextSentence(string text, bool final)
    {
        var start = 0;
        while (start < text.Length && char.IsWhiteSpace(text[start]))
        {
            start++;
        }

        for (var stop = start; stop < text.Length; stop++)
        {
            if (text[stop] is not ('.' or '!' or '?' or '\n') || (text[stop] == '.' && (FollowsAbbreviation(text, stop) || NumbersAListItem(text, stop))))
            {
                continue;
            }

            var markersEnd = stop + 1;
            var sawMarker = false;
            var next = markersEnd;
            while (true)
            {
                while (next < text.Length && char.IsWhiteSpace(text[next]))
                {
                    next++;
                }

                if (next == text.Length)
                {
                    return final ? text.Length : null;
                }

                var marker = BareMarker.Match(text, next);
                if (marker.Success && marker.Index == next)
                {
                    sawMarker = true;
                    markersEnd = next = marker.Index + marker.Length;
                    continue;
                }

                if (!final && CouldBecomeMarker(text, next))
                {
                    return null;
                }

                break;
            }

            if (char.IsUpper(text[next]) || text[next] is '¿' or '¡'
                || (text[stop] == '\n' && (text[next] is '-' or '*' or '+' or '•' || char.IsAsciiDigit(text[next]))))
            {
                return markersEnd;
            }

            if (sawMarker)
            {
                return stop + 1;
            }
        }

        return final && text.Length > 0 ? text.Length : null;
    }

    private static bool FollowsAbbreviation(string text, int stop)
    {
        var start = stop;
        while (start > 0 && char.IsLetter(text[start - 1]))
        {
            start--;
        }

        return start < stop && Abbreviations.Contains(text[start..stop]);
    }

    /// <summary>True for the stop of "1." that opens a numbered list item, which never ends a sentence.</summary>
    private static bool NumbersAListItem(string text, int stop)
    {
        var start = stop;
        while (start > 0 && char.IsAsciiDigit(text[start - 1]))
        {
            start--;
        }

        if (start == stop)
        {
            return false;
        }

        while (start > 0 && text[start - 1] is ' ' or '\t')
        {
            start--;
        }

        return start == 0 || text[start - 1] == '\n';
    }

    /// <summary>True when the text from <paramref name="index"/> to its end is the start of a marker still arriving.</summary>
    private static bool CouldBecomeMarker(string text, int index)
    {
        var rest = text.AsSpan(index);
        if (rest[0] != '[')
        {
            return false;
        }

        if (rest.Length == 1)
        {
            return true;
        }

        if (rest[1] != 'F')
        {
            return false;
        }

        foreach (var character in rest[2..])
        {
            if (!char.IsAsciiDigit(character))
            {
                return false;
            }
        }

        return true;
    }
}
