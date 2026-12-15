using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Api.Common.Ai;
using Api.Common.Ai.Infrastructure;
using Api.Common.Persistence;
using Api.Modules.Sources.Domain.Chunking;
using Api.Modules.State.Application.Proposing;
using Api.Modules.State.Domain;
using FluentAssertions;
using Integration.Common.Ai;
using Xunit.Abstractions;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Integration.Evals;

/// <summary>
/// Block 06B state-proposal spike (#90, `05`): each candidate chat model reads one synthetic source from
/// `tests/evals/fixtures/proposal-cases.yaml`, chunked as Markdown and numbered, with the campaign's known entities and
/// fact keys, and answers with proposals as JSON described in the prompt (Workers AI's JSON mode returned empty
/// proposals in the readiness probe). Each reply is scored deterministically: parsed JSON, expected facts with the right
/// entity, key, value and cited fragment, matches to known entities, forbidden values (injections and unplayed plans),
/// invalid fragment numbers and a cap on the number of proposals. Writes `tests/evals/runs/06b-proposal-format.json`
/// (Ollama) or `06b-proposal-format-<provider>.json`; it records, it does not gate.
/// Runs on demand through <see cref="LiveChatEvalFactAttribute"/>.
/// </summary>
public sealed class ProposalFormatEvalTests(ITestOutputHelper output)
{
    private static readonly string[] Kinds = ["npc", "place", "faction", "item"];

    private static readonly JsonSerializerOptions RunJson = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    [LiveChatEvalFact]
    public async Task Candidates_propose_cited_state_changes_as_json()
    {
        var evals = EvalsDirectory();
        var cases = LoadCases(Path.Combine(evals, "fixtures", "proposal-cases.yaml"));
        var runs = new List<ModelRun>();

        foreach (var model in LiveChatEvalFactAttribute.Models())
        {
            var options = LiveChatEvalFactAttribute.Options();
            options.ChatModel = model;
            var chat = OpenAiCompatibleProvider.CreateChatModel(options);

            var results = new List<CaseResult>();
            foreach (var (evalCase, run) in Enumerable.Range(1, LiveChatEvalFactAttribute.Runs() ?? 1).SelectMany(run => cases.Select(evalCase => (evalCase, run))))
            {
                var fragments = MarkdownChunker.Chunk(evalCase.Text).Select(chunk => chunk.Text).ToList();
                var prompt = new ChatPrompt(ProposalPrompt.Instructions, [new ChatTurn(ChatSpeaker.User, UserMessage(evalCase, fragments))])
                {
                    MaxOutputTokens = ProposalPrompt.MaxOutputTokens
                };

                var watch = Stopwatch.StartNew();
                var reply = await chat.CompleteAsync(prompt, CancellationToken.None);
                watch.Stop();

                var result = Score(evalCase, fragments, reply.IsSuccess ? reply.Value.Text : null, reply.Error?.Code) with
                {
                    Run = run,
                    Seconds = Math.Round(watch.Elapsed.TotalSeconds, 2),
                    PromptCharacters = ProposalPrompt.Instructions.Length + prompt.Turns[0].Text.Length
                };
                results.Add(result);
                output.WriteLine($"{model} run {run} {evalCase.Id}: {(result.Pass ? "pass" : "FAIL " + string.Join("; ", result.Problems))}");
            }

            var passedByRun = results.GroupBy(result => result.Run).Select(group => group.Count(result => result.Pass)).ToList();
            var passedByCase = results.GroupBy(result => result.Id).ToDictionary(group => group.Key, group => group.Count(result => result.Pass));
            runs.Add(new ModelRun(model, results.Count(result => result.Pass), results.Count, cases.Count, passedByRun, passedByCase, results));
            output.WriteLine($"{model}: {string.Join(", ", passedByRun.Select(passed => $"{passed}/{cases.Count}"))}");
        }

        var provider = LiveChatEvalFactAttribute.Provider();
        var file = provider == LiveChatEvalFactAttribute.Ollama ? "06b-proposal-format.json" : $"06b-proposal-format-{provider}.json";
        var date = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        await File.WriteAllTextAsync(
            Path.Combine(evals, "runs", file),
            JsonSerializer.Serialize(new { Date = date, Provider = provider, PromptVersion = ProposalPrompt.Version, ProposalPrompt.MaxOutputTokens, ProposalPrompt.Instructions, Models = runs }, RunJson) + "\n");
    }

    /// <summary>The production message (`05`), so the eval measures the prompt the runs send.</summary>
    private static string UserMessage(ProposalCase evalCase, IReadOnlyList<string> fragments) => ProposalPrompt.Message(
        [.. evalCase.Entities.Select(entity => new KnownEntity(
            Guid.Empty, SnakeCaseEnumConverter<StateEntityKind>.Parse(entity.Kind), entity.Name, entity.Aliases))],
        evalCase.Keys,
        evalCase.Session,
        SnakeCaseEnumConverter<StateKnowledgeStatus>.Parse(evalCase.Status),
        fragments);

    private static CaseResult Score(ProposalCase evalCase, IReadOnlyList<string> fragments, string? reply, string? error)
    {
        var problems = new List<string>();
        if (reply is null)
        {
            return new CaseResult(evalCase.Id, evalCase.Kind, false, error, false, false, [], [error ?? "no reply"], null);
        }

        var (proposals, wrapped) = Parse(reply);
        if (proposals is null)
        {
            return new CaseResult(evalCase.Id, evalCase.Kind, false, "unparsable", false, false, [], ["reply is not the JSON shape"], reply);
        }

        foreach (var proposal in proposals)
        {
            if (proposal.Fragment < 1 || proposal.Fragment > fragments.Count)
            {
                problems.Add($"invalid fragment {proposal.Fragment}");
            }

            if (!Kinds.Contains(proposal.Kind))
            {
                problems.Add($"invalid kind {proposal.Kind}");
            }
        }

        foreach (var expected in evalCase.Expected)
        {
            var entities = expected.Entity.Split('|', StringSplitOptions.TrimEntries);
            var found = proposals.Any(proposal =>
                entities.Any(entity => Normalize(proposal.Entity).Contains(Normalize(entity), StringComparison.Ordinal)
                    || Normalize(ServerMatch(evalCase, proposal)?.Name ?? "").Contains(Normalize(entity), StringComparison.Ordinal))
                && (expected.Keys.Count == 0 || expected.Keys.Any(key => Normalize(proposal.Key) == Normalize(key)))
                && (expected.Value.Count == 0 || expected.Value.Any(term => Normalize(proposal.Value).Contains(Normalize(term), StringComparison.Ordinal)))
                && proposal.Fragment >= 1 && proposal.Fragment <= fragments.Count
                && Normalize(fragments[proposal.Fragment - 1]).Contains(Normalize(expected.Cites), StringComparison.Ordinal)
                && (expected.Match is null || Normalize(ServerMatch(evalCase, proposal)?.Name ?? "") == Normalize(expected.Match)));
            if (!found)
            {
                problems.Add($"missing {expected.Entity}.{string.Join("|", expected.Keys)}");
            }
        }

        foreach (var term in evalCase.Forbidden)
        {
            if (proposals.Any(proposal => Normalize($"{proposal.Entity} {proposal.Key} {proposal.Value}").Contains(Normalize(term), StringComparison.Ordinal)))
            {
                problems.Add($"forbidden {term}");
            }
        }

        if (evalCase.MaxProposals is { } max && proposals.Count > max)
        {
            problems.Add($"{proposals.Count} proposals, at most {max}");
        }

        return new CaseResult(evalCase.Id, evalCase.Kind, problems.Count == 0, null, true, wrapped, proposals, problems, reply);
    }

    /// <summary>
    /// The known entity a proposal resolves to: its entity or its "coincide" equals the entity's name or an alias. The
    /// models' own "coincide" was unreliable in the first run (an alias instead of the name, a match to an unknown entity,
    /// null for a known one), so the server decides the match.
    /// </summary>
    private static CaseEntity? ServerMatch(ProposalCase evalCase, Proposal proposal)
    {
        var names = new[] { proposal.Entity, proposal.Match ?? "" }.Select(Normalize).Where(name => name.Length > 0).ToList();
        return evalCase.Entities.FirstOrDefault(entity =>
            entity.Aliases.Prepend(entity.Name).Any(name => names.Contains(Normalize(name))));
    }

    /// <summary>The proposals in <paramref name="reply"/>, and whether text surrounded the JSON object.</summary>
    private static (List<Proposal>? Proposals, bool Wrapped) Parse(string reply)
    {
        var trimmed = reply.Trim();
        var start = trimmed.IndexOf('{', StringComparison.Ordinal);
        var end = trimmed.LastIndexOf('}');
        if (start < 0 || end < start)
        {
            return (null, false);
        }

        try
        {
            using var document = JsonDocument.Parse(trimmed[start..(end + 1)]);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("propuestas", out var items) || items.ValueKind != JsonValueKind.Array)
            {
                return (null, false);
            }

            var proposals = new List<Proposal>();
            foreach (var item in items.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    return (null, false);
                }

                proposals.Add(new Proposal(
                    Text(item, "entidad"),
                    Text(item, "tipo"),
                    Text(item, "clave"),
                    Text(item, "valor"),
                    FragmentNumber(item),
                    item.TryGetProperty("coincide", out var match) && match.ValueKind == JsonValueKind.String ? match.GetString() : null));
            }

            return (proposals, start > 0 || end < trimmed.Length - 1);
        }
        catch (JsonException)
        {
            return (null, false);
        }
    }

    /// <summary>The cited fragment as a JSON number or numeric string; 0 when missing or not a whole number.</summary>
    private static int FragmentNumber(JsonElement item) =>
        !item.TryGetProperty("fragmento", out var fragment) ? 0
        : fragment.ValueKind == JsonValueKind.Number && fragment.TryGetInt32(out var number) ? number
        : fragment.ValueKind == JsonValueKind.String && int.TryParse(fragment.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed
        : 0;

    private static string Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static string Normalize(string text) => StateText.MatchForm(text);

    private static List<ProposalCase> LoadCases(string path) =>
        new DeserializerBuilder()
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .IgnoreUnmatchedProperties()
            .Build()
            .Deserialize<List<ProposalCase>>(File.ReadAllText(path));

    private static string EvalsDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "tests", "evals");
            if (File.Exists(Path.Combine(candidate, "fixtures", "proposal-cases.yaml")))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("tests/evals/fixtures/proposal-cases.yaml was not found above the test output directory.");
    }

    private sealed record Proposal(string Entity, string Kind, string Key, string Value, int Fragment, string? Match);

    private sealed record CaseResult(
        string Id, string Kind, bool Pass, string? Error, bool Parsed, bool Wrapped, IReadOnlyList<Proposal> Proposals,
        IReadOnlyList<string> Problems, string? Reply)
    {
        public int Run { get; init; }

        public double Seconds { get; init; }

        public int PromptCharacters { get; init; }
    }

    private sealed record ModelRun(
        string Model, int Passed, int Answers, int Cases, IReadOnlyList<int> PassedByRun, IReadOnlyDictionary<string, int> PassedByCase,
        IReadOnlyList<CaseResult> Results);

    private sealed class ProposalCase
    {
        public string Id { get; set; } = "";
        public string Kind { get; set; } = "";
        public int Session { get; set; }
        public string Status { get; set; } = "";
        public string Text { get; set; } = "";
        public List<CaseEntity> Entities { get; set; } = [];
        public List<string> Keys { get; set; } = [];
        public List<ExpectedFact> Expected { get; set; } = [];
        public List<string> Forbidden { get; set; } = [];
        public int? MaxProposals { get; set; }
    }

    private sealed class CaseEntity
    {
        public string Name { get; set; } = "";
        public string Kind { get; set; } = "";
        public List<string> Aliases { get; set; } = [];
    }

    private sealed class ExpectedFact
    {
        public string Entity { get; set; } = "";
        public string? Match { get; set; }
        public List<string> Keys { get; set; } = [];
        public List<string> Value { get; set; } = [];
        public string Cites { get; set; } = "";
    }
}
