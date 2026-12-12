using System.Text;
using System.Text.RegularExpressions;
using Api.Modules.Chat.Domain;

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
    IReadOnlyList<AnswerCitation> Citations,
    int DroppedMarkers,
    int RemovedSentences);

/// <summary>
/// Turns the model's streamed reply into what the operator may see (`05`, Grounded answers): it holds back each
/// sentence until it ends, drops markers outside the evidence, renumbers the rest by first appearance and removes
/// every sentence without a valid marker, except the limitation phrase as the first sentence.
/// </summary>
public sealed class AnswerStream(IReadOnlyList<PackedFragment> fragments)
{
    private readonly Dictionary<int, PackedFragment> _byNumber = fragments.ToDictionary(fragment => fragment.Number);

    public const string LimitationPhrase = "Las notas no lo dicen.";
    public const int MaxClosestFragments = 3;

    private static readonly Regex Marker = new(@"\[F(\d+)\]", RegexOptions.CultureInvariant);
    private static readonly Regex InvalidMarkerWithSpace = new(@"\s*\[F(\d+)\]", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> Abbreviations = new(StringComparer.Ordinal) { "Sr", "Sra", "Srta", "Dr", "Dra", "Ud", "Uds", "ej" };

    private readonly StringBuilder _pending = new();
    private readonly StringBuilder _answer = new();
    private readonly Dictionary<int, int> _numbers = [];
    private readonly List<AnswerCitation> _cited = [];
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
            foreach (var fragment in fragments.Where(fragment => !cited.Contains(fragment.Number)).Take(MaxClosestFragments))
            {
                var closest = new AnswerCitation(null, ChatCitationRole.Closest, fragment);
                citations.Add(closest);
                events.Add(new AnswerCitationEvent(closest));
            }
        }

        var outcome = new AnswerOutcome(
            Answer,
            _limitation ? ChatGrounding.Limitation : ChatGrounding.Cited,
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
        if (first && Marker.Replace(sentence, "").Trim() == LimitationPhrase)
        {
            _limitation = true;
        }

        var valid = Marker.Matches(sentence)
            .Select(match => int.Parse(match.Groups[1].ValueSpan, provider: System.Globalization.CultureInfo.InvariantCulture))
            .Where(IsInEvidence)
            .ToList();

        var withoutInvalid = InvalidMarkerWithSpace.Replace(sentence, match =>
        {
            if (IsInEvidence(match.Groups[1].Value))
            {
                return match.Value;
            }

            _droppedMarkers++;

            // The space before a dropped marker goes with it, unless another marker follows and needs it.
            var end = match.Index + match.Length;
            return end < sentence.Length && sentence[end] == '[' ? match.Value[..match.Value.IndexOf('[', StringComparison.Ordinal)] : "";
        });

        var keptUncited = first && _limitation && withoutInvalid.Trim() == LimitationPhrase;
        if (valid.Count == 0 && !keptUncited)
        {
            _removedSentences++;
            return;
        }

        foreach (var number in valid.Where(number => !_numbers.ContainsKey(number)))
        {
            _numbers[number] = _numbers.Count + 1;
            var citation = new AnswerCitation(_numbers[number], ChatCitationRole.Cited, _byNumber[number]);
            _cited.Add(citation);
            events.Add(new AnswerCitationEvent(citation));
        }

        var renumbered = Marker.Replace(withoutInvalid, match =>
            $"[{_numbers[int.Parse(match.Groups[1].ValueSpan, provider: System.Globalization.CultureInfo.InvariantCulture)]}]");
        events.Add(Emit(renumbered));
    }

    private AnswerTextEvent Emit(string text)
    {
        if (_answer.Length == 0)
        {
            text = text.TrimStart();
        }

        _answer.Append(text);
        return new AnswerTextEvent(text);
    }

    private bool IsInEvidence(string digits) =>
        int.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number)
        && IsInEvidence(number);

    private bool IsInEvidence(int number) => _byNumber.ContainsKey(number);

    /// <summary>
    /// The length of the first whole sentence in <paramref name="text"/>, or null while it may still go on. A sentence
    /// ends at <c>.</c>, <c>!</c>, <c>?</c> or a line break followed by markers, whitespace and an uppercase letter,
    /// <c>¿</c>, <c>¡</c> or the end of the reply. Markers after the stop belong to that sentence, unless the text
    /// after them does not start a new one: then they open the next.
    /// </summary>
    internal static int? NextSentence(string text, bool final)
    {
        for (var stop = 0; stop < text.Length; stop++)
        {
            if (text[stop] is not ('.' or '!' or '?' or '\n') || (text[stop] == '.' && FollowsAbbreviation(text, stop)))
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

                var marker = Marker.Match(text, next);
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

            if (char.IsUpper(text[next]) || text[next] is '¿' or '¡')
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
