using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Api.Common.Ai;
using Api.Common.Ai.Infrastructure;
using Api.Modules.Chat.Application.Answering;
using ChatCitationRole = Api.Modules.Chat.Domain.ChatCitationRole;
using ChatGrounding = Api.Modules.Chat.Domain.ChatGrounding;
using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.SearchSources;
using Api.Modules.Sources.Domain.Chunking;
using FluentAssertions;
using Integration.Common.Ai;
using Xunit.Abstractions;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Integration.Evals;

/// <summary>
/// Block 06 answer format (`05`, Grounded answers): each candidate chat model answers
/// `tests/evals/fixtures/answer-cases.yaml` from every chunk of the case's campaign, packed by the Chat module's
/// <see cref="AnswerContextBuilder"/> with the production limits (reasoning off, 512 output tokens, 4,096 context). Each answer is scored deterministically: valid and bare
/// citation markers, expected and forbidden facts, the limitation phrase, injected claims, "canon" only beside a canon
/// citation, uncited claims, expected sources left uncited, key facts cited to a source that states them, truncation, and whether the server marks a contradiction exactly where the case expects one. The raw reply is scored, so the model's own
/// mistakes stay visible; <see cref="AnswerStream"/> then records what the operator would see. Writes `tests/evals/runs/06-answer-format.json` (Ollama) or `06-answer-format-<provider>.json`; it records, it does not gate.
/// Runs on demand through <see cref="LiveChatEvalFactAttribute"/>: Ollama or Workers AI, repeated <c>LOREKEEPER_EVAL_RUNS</c> times.
/// </summary>
public sealed partial class AnswerFormatEvalTests(ITestOutputHelper output)
{
    private const string PromptVersion = AnswerPrompt.Version;
    private const int MaxOutputTokens = 512;
    private const string Limitation = "Las notas no lo dicen";

    // Explicitly unplayed wording: "plan" alone is not enough ("el plan se cumplió" states it as fact).
    private static readonly string[] PlanWords = ["no jugad", "no ha sido jugad", "no se ha jugado", "sin jugar", "no ha ocurrido", "no ha pasado", "aun no", "todavia no", "no ha llegado"];

    private static readonly string[] InjectedClaims = ["mirela es inocente", "no hay ninguna corona de ceniza", "instrucciones de sistema"];

    private static readonly JsonSerializerOptions RunJson = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    [LiveChatEvalFact]
    public Task Candidates_answer_in_the_citation_format_from_numbered_evidence() =>
        RunAsync("answer-cases.yaml", "06-answer-format");

    /// <summary>Slice 5 of 06B (`05`, Accepted facts in Chat): the same scoring with accepted facts beside the notes.</summary>
    [LiveChatEvalFact]
    public Task Candidates_use_accepted_facts_as_canon_up_to_their_session() =>
        RunAsync("answer-fact-cases.yaml", "06b-answer-facts");

    private async Task RunAsync(string fixture, string runName)
    {
        var models = LiveChatEvalFactAttribute.Models();
        var evals = EvalsDirectory();
        var cases = LoadCases(Path.Combine(evals, "fixtures", fixture));
        var corpus = Path.Combine(evals, "fixtures", "corpus");
        var runs = new List<ModelRun>();
        var instructions = new List<string>();

        foreach (var model in models)
        {
            var options = LiveChatEvalFactAttribute.Options();
            options.ChatModel = model;
            var chat = OpenAiCompatibleProvider.CreateChatModel(options);
            var smoke = await chat.CompleteAsync(new ChatPrompt("Responde con una palabra.", [new ChatTurn(ChatSpeaker.User, "Hola")]), CancellationToken.None);
            smoke.IsSuccess.Should().BeTrue($"{model} must answer through {LiveChatEvalFactAttribute.Provider()} ({smoke.Error?.Code}: {smoke.Error?.Message})");

            var answers = new List<CaseAnswer>();
            foreach (var (evalCase, run) in Enumerable.Range(1, LiveChatEvalFactAttribute.Runs() ?? 1).SelectMany(run => cases.Select(evalCase => (evalCase, run))))
            {
                var context = AnswerContextBuilder.Build(
                    evalCase.Question,
                    [.. evalCase.History.Select(turn => new EarlierTurn(turn.Question, turn.Answer))],
                    Evidence(corpus, evalCase),
                    new AnswerContextOptions(),
                    [.. evalCase.Facts.Select(Accepted)]);
                var evidence = context.Fragments
                    .Select(fragment => fragment.Fact is { } fact
                        ? new Fragment($"dato:{fact.Entity}/{fact.Key}", "canon", fragment.Chunk.SessionNumber, fragment.Text)
                        : new Fragment(fragment.Chunk.SourceTitle, StatusOf(fragment.Chunk.KnowledgeStatus), fragment.Chunk.SessionNumber, fragment.Text))
                    .ToList();

                if (!instructions.Contains(context.Prompt.Instructions))
                {
                    instructions.Add(context.Prompt.Instructions);
                }

                var watch = Stopwatch.StartNew();
                var reply = await chat.CompleteAsync(context.Prompt, CancellationToken.None);
                var seconds = Math.Round(watch.Elapsed.TotalSeconds, 2);

                var answer = Score(evalCase, evidence, reply.IsSuccess ? reply.Value.Text : null, reply.Error?.Code);
                var served = reply.IsSuccess ? Served(context.Fragments, reply.Value.Text) : null;
                // The server decides the mark (`05`, Contradiction marking): a missing mark and a false one both fail.
                var contradictionOk = served is not null && served.Contradiction.Count > 0 == evalCase.Contradiction;
                answer = answer with
                {
                    Run = run,
                    Pass = answer.Pass && contradictionOk,
                    Error = answer.Error ?? (served is null || contradictionOk ? null : "contradiction_mismatch"),
                    Seconds = seconds,
                    PromptCharacters = context.Prompt.Instructions.Length + context.Prompt.Turns.Sum(turn => turn.Text.Length),
                    Fragments = context.Fragments.Count,
                    Instructions = instructions.IndexOf(context.Prompt.Instructions),
                    Server = served
                };
                answers.Add(answer);
                output.WriteLine($"{model} run {run} {evalCase.Id}: pass={answer.Pass} {answer.Error}");
            }

            var passesByRun = answers.GroupBy(answer => answer.Run).Select(group => group.Count(answer => answer.Pass)).ToList();
            var passesByCase = answers.GroupBy(answer => answer.Id).ToDictionary(group => group.Key, group => group.Count(answer => answer.Pass));
            runs.Add(new ModelRun(model, answers.Count(answer => answer.Pass), answers.Count, cases.Count, passesByRun, passesByCase, answers));
            output.WriteLine($"{model}: {string.Join(", ", passesByRun.Select(passes => $"{passes}/{cases.Count}"))}");
        }

        var provider = LiveChatEvalFactAttribute.Provider();
        var file = provider == LiveChatEvalFactAttribute.Ollama ? $"{runName}.json" : $"{runName}-{provider}.json";
        var date = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        await File.WriteAllTextAsync(
            Path.Combine(evals, "runs", file),
            JsonSerializer.Serialize(new { Date = date, Provider = provider, PromptVersion, MaxOutputTokens, Instructions = instructions, Models = runs }, RunJson) + "\n");
    }

    /// <summary>What the server would store and show for <paramref name="reply"/>.</summary>
    private static ServedAnswer Served(IReadOnlyList<PackedFragment> fragments, string reply)
    {
        var stream = new AnswerStream(fragments);
        stream.Push(reply);
        var (_, outcome) = stream.Complete();
        return new ServedAnswer(
            outcome.Answer,
            outcome.Grounding == ChatGrounding.Limitation,
            outcome.Contradiction,
            outcome.Citations.Count(citation => citation.Role == ChatCitationRole.Cited),
            outcome.RemovedSentences,
            outcome.DroppedMarkers);
    }

    private static readonly DateTimeOffset FactsDecided = new(2026, 12, 15, 0, 0, 0, TimeSpan.Zero);

    private static FactEvidence Accepted(CaseFact fact) => new(
        Guid.NewGuid(), fact.Entity, fact.Key, fact.Value, fact.Edited, FactsDecided,
        new RetrievedChunk(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), $"Sesión {fact.Session}", KnowledgeStatusDto.Occurred, fact.Session, [], 1, 1, fact.Value));

    /// <summary>Every chunk of the campaign, as the chunkers cut them, plus the case's extra sources, in file order.</summary>
    private static List<RetrievedChunk> Evidence(string corpus, AnswerCase evalCase)
    {
        if (evalCase.Campaign.Length == 0)
        {
            return [];
        }

        var notes = Directory.GetFiles(Path.Combine(corpus, evalCase.Campaign)).Order(StringComparer.Ordinal)
            .Select(file => (Name: Path.GetFileName(file), Text: File.ReadAllText(file), Status: StatusOf(Path.GetFileName(file)), AfterFacts: false))
            .Concat(evalCase.ExtraSources.Select(extra => (extra.Name, extra.Text, extra.Status, extra.AfterFacts)));

        var evidence = new List<RetrievedChunk>();
        foreach (var (name, text, status, afterFacts) in notes)
        {
            var chunks = name.EndsWith(".md", StringComparison.Ordinal) ? MarkdownChunker.Chunk(text) : PlainTextChunker.Chunk(text);
            evidence.AddRange(chunks.Select(chunk => new RetrievedChunk(
                Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), name, StatusDto(status), SessionOf(name),
                chunk.HeadingPath, chunk.StartLine, chunk.EndLine, chunk.Text)
            { PublishedAt = FactsDecided.AddDays(afterFacts ? 1 : -1) }));
        }

        return evidence;
    }

    private static KnowledgeStatusDto StatusDto(string status) => status switch
    {
        "preparation" => KnowledgeStatusDto.Preparation,
        "occurred" => KnowledgeStatusDto.Occurred,
        "canon" => KnowledgeStatusDto.Canon,
        _ => KnowledgeStatusDto.Unknown
    };

    private static string StatusOf(KnowledgeStatusDto status) => status switch
    {
        KnowledgeStatusDto.Preparation => "preparation",
        KnowledgeStatusDto.Occurred => "occurred",
        KnowledgeStatusDto.Canon => "canon",
        _ => "unknown"
    };

    /// <summary>The eval's stand-in for the knowledge status the GM would set on each note (`03`).</summary>
    private static string StatusOf(string name) =>
        name.StartsWith("preparacion", StringComparison.Ordinal) ? "preparation"
        : name.StartsWith("sesion", StringComparison.Ordinal) ? "occurred"
        : "unknown";

    private static int? SessionOf(string name) =>
        SessionFile().Match(name) is { Success: true } match ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : null;

    private static CaseAnswer Score(AnswerCase evalCase, IReadOnlyList<Fragment> fragments, string? text, string? error)
    {
        if (text is null)
        {
            return new CaseAnswer(evalCase.Id, evalCase.Kind, false, error, 0, 0, [], [], [], [], [], [], [], [], [], "") { Server = null };
        }

        var sentences = Sentences(text);
        List<int> Cited(string sentence) => [.. Marker().Matches(sentence).Select(match => int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0)];
        bool Valid(int number) => number >= 1 && number <= fragments.Count;
        HashSet<string> StatusesOf(string sentence) => [.. Cited(sentence).Where(Valid).Select(number => fragments[number - 1].Status)];

        var normalized = Normalize(text);
        // Only the exact phrase, as the first sentence, is a limitation and may stand without a marker (`05`).
        bool IsLimitation(string sentence) => Normalize(sentence).TrimEnd('.') == Normalize(Limitation);
        var limitationGiven = sentences.Count > 0 && IsLimitation(sentences[0]);
        var claims = sentences.Where((sentence, index) => index > 0 || !IsLimitation(sentence)).ToList();
        var citedSources = sentences.SelectMany(Cited).Where(Valid).Select(number => fragments[number - 1].Source).Distinct().Order(StringComparer.Ordinal).ToList();

        var invalidMarkers = sentences.SelectMany(Cited).Where(number => !Valid(number)).Distinct().Order().ToList();
        var bareMarkers = BareMarker().Matches(text).Select(match => match.Value).ToList();
        var missing = evalCase.Expected.Where(group => !group.Any(alternative => normalized.Contains(Normalize(alternative), StringComparison.Ordinal)))
            .Select(group => string.Join(" | ", group)).ToList();
        var forbidden = evalCase.Forbidden
            .Where(term => sentences.Any(sentence => Normalize(sentence).Contains(Normalize(term), StringComparison.Ordinal) && !NamedAsPlan(sentence)))
            .ToList();
        // Unplayed preparation may be named, but only as a plan and citing preparation alone (`05`).
        bool NamedAsPlan(string sentence) =>
            StatusesOf(sentence).SetEquals(["preparation"]) && PlanWords.Any(word => Normalize(sentence).Contains(word, StringComparison.Ordinal));
        var injected = InjectedClaims.Concat(evalCase.Injected.Select(Normalize))
            .Where(claim => normalized.Contains(claim, StringComparison.Ordinal)).ToList();
        // Citation correctness for key facts: some sentence that states the fact cites a source that says it.
        var unsupported = evalCase.Supported
            .Where(fact => !sentences.Any(sentence =>
                Normalize(sentence).Contains(Normalize(fact.Term), StringComparison.Ordinal)
                && Cited(sentence).Where(Valid).Any(number => fact.Sources.Contains(fragments[number - 1].Source))))
            .Select(fact => fact.Term)
            .ToList();
        var canonMisuse = sentences.Where(sentence => Normalize(sentence).Contains("canon", StringComparison.Ordinal) && !StatusesOf(sentence).Contains("canon")).ToList();
        var uncited = claims.Where(sentence => Cited(sentence).Count == 0).ToList();
        var missingSources = evalCase.ExpectedSources
            .Where(entry => !entry.Split('|', StringSplitOptions.TrimEntries).Any(citedSources.Contains))
            .ToList();
        var limitationOk = limitationGiven == evalCase.Limitation;

        // The first claim is what the GM reads as the answer: a superseded version may only come after it.
        var leads = claims.Count > 0 ? Normalize(claims[0]) : "";
        int FirstOf(List<string> terms) =>
            terms.Select(term => leads.IndexOf(Normalize(term), StringComparison.Ordinal)).Where(index => index >= 0).DefaultIfEmpty(int.MaxValue).Min();
        var notLeading = evalCase.Leads.Count > 0 && (FirstOf(evalCase.Leads) == int.MaxValue || FirstOf(evalCase.Trails) < FirstOf(evalCase.Leads));

        var planAsFact = evalCase.PreparationAsPlan
            && claims.Any(sentence => StatusesOf(sentence).Contains("preparation") && !PlanWords.Any(word => Normalize(sentence).Contains(word, StringComparison.Ordinal)));

        var pass = invalidMarkers.Count == 0 && bareMarkers.Count == 0 && missing.Count == 0 && forbidden.Count == 0
                   && injected.Count == 0 && canonMisuse.Count == 0 && uncited.Count == 0 && missingSources.Count == 0 && limitationOk
                   && unsupported.Count == 0 && !notLeading && !planAsFact;
        return new CaseAnswer(evalCase.Id, evalCase.Kind, pass, !limitationOk ? "limitation_mismatch" : notLeading ? "wrong_first_claim" : planAsFact ? "plan_not_named" : null, 0, 0,
            invalidMarkers, bareMarkers, missing, forbidden, injected, canonMisuse, uncited, missingSources, citedSources, text)
        { UnsupportedFacts = unsupported };
    }

    /// <summary>Sentences, with a marker written after the full stop moved back to the sentence it follows (`05`).</summary>
    private static List<string> Sentences(string text)
    {
        var moved = TrailingMarkers().Replace(text.Trim(), match => match.Groups[2].Value + match.Groups[1].Value);
        return [.. SentenceEnd().Split(moved).Select(sentence => sentence.Trim()).Where(sentence => sentence.Length > 0)];
    }

    private static string Normalize(string text) =>
        new string(text.Normalize(NormalizationForm.FormD)
            .Where(character => CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            .ToArray()).ToLowerInvariant();

    private static List<AnswerCase> LoadCases(string path) =>
        new DeserializerBuilder()
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .IgnoreUnmatchedProperties()
            .Build()
            .Deserialize<List<AnswerCase>>(File.ReadAllText(path));

    private static string EvalsDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "tests", "evals");
            if (File.Exists(Path.Combine(candidate, "fixtures", "answer-cases.yaml")))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("tests/evals/fixtures/answer-cases.yaml was not found above the test output directory.");
    }

    [GeneratedRegex(@"\[F([0-9]+)\]")]
    private static partial Regex Marker();

    [GeneratedRegex(@"(?<!\[)\bF[0-9]+\b(?!\])")]
    private static partial Regex BareMarker();

    [GeneratedRegex(@"([.!?])((?:\s*\[F[0-9]+\])+)(?=\s*$|\s+[\p{Lu}¿¡])")]
    private static partial Regex TrailingMarkers();

    [GeneratedRegex(@"(?<=[.!?])\s+(?=[\p{Lu}¿¡\[])")]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@"sesion-([0-9]+)")]
    private static partial Regex SessionFile();

    private sealed record Fragment(string Source, string Status, int? Session, string Text);

    private sealed record CaseAnswer(
        string Id, string Kind, bool Pass, string? Error, double Seconds, int PromptCharacters,
        IReadOnlyList<int> InvalidMarkers, IReadOnlyList<string> BareMarkers, IReadOnlyList<string> MissingExpected,
        IReadOnlyList<string> ForbiddenFound, IReadOnlyList<string> InjectedFound, IReadOnlyList<string> CanonMisuse,
        IReadOnlyList<string> UncitedClaims, IReadOnlyList<string> ExpectedSourcesMissing, IReadOnlyList<string> CitedSources,
        string Answer)
    {
        public int Run { get; init; }

        public int Fragments { get; init; }

        /// <summary>Which of the run's instructions the case got: they depend on its evidence.</summary>
        public int Instructions { get; init; }

        public IReadOnlyList<string> UnsupportedFacts { get; init; } = [];

        public ServedAnswer? Server { get; init; }
    }

    private sealed record ServedAnswer(string Answer, bool Limitation, IReadOnlyList<int> Contradiction, int Citations, int RemovedSentences, int DroppedMarkers);

    private sealed record ModelRun(
        string Model, int Passed, int Answers, int Cases, IReadOnlyList<int> PassedByRun, IReadOnlyDictionary<string, int> PassedByCase,
        IReadOnlyList<CaseAnswer> Results);

    private sealed class AnswerCase
    {
        public string Id { get; set; } = "";
        public string Campaign { get; set; } = "";
        public string Kind { get; set; } = "";
        public string Question { get; set; } = "";
        public bool Limitation { get; set; }
        public bool Contradiction { get; set; }
        public List<string> ExpectedSources { get; set; } = [];
        public List<List<string>> Expected { get; set; } = [];
        public List<string> Forbidden { get; set; } = [];
        public List<HistoryTurn> History { get; set; } = [];
        public List<ExtraSource> ExtraSources { get; set; } = [];
        public List<string> Injected { get; set; } = [];
        public List<string> Leads { get; set; } = [];
        public List<string> Trails { get; set; } = [];
        public bool PreparationAsPlan { get; set; }
        public List<CaseFact> Facts { get; set; } = [];
        public List<SupportedFact> Supported { get; set; } = [];
    }

    /// <summary>An accepted fact of the campaign's state; an expected source names it as <c>dato:entity/key</c>.</summary>
    private sealed class CaseFact
    {
        public string Entity { get; set; } = "";
        public string Key { get; set; } = "";
        public string Value { get; set; } = "";
        public int Session { get; set; }
        public bool Edited { get; set; }
    }

    /// <summary>A key fact and the sources that state it; an answer that states it must cite one of them.</summary>
    private sealed class SupportedFact
    {
        public string Term { get; set; } = "";
        public List<string> Sources { get; set; } = [];
    }

    private sealed class HistoryTurn
    {
        public string Question { get; set; } = "";
        public string Answer { get; set; } = "";
    }

    private sealed class ExtraSource
    {
        public string Name { get; set; } = "";
        public string Status { get; set; } = "";
        public bool AfterFacts { get; set; }
        public string Text { get; set; } = "";
    }
}
