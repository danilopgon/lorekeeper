using System.Globalization;
using System.Text.Json;
using Api.Common.Ai.Infrastructure;
using Api.Modules.State.Application.ReciteStateFact;
using Integration.Common.Ai;
using Xunit.Abstractions;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Integration.Evals;

/// <summary>
/// Block 06B Re-citar (`05`): each chat model names the fragment that states a fact, over
/// `tests/evals/fixtures/recite-cases.yaml`. Writes `tests/evals/runs/06b-recite-&lt;provider&gt;.json`; it records, it does not gate.
/// Runs on demand through <see cref="LiveChatEvalFactAttribute"/>.
/// </summary>
public sealed class ReciteEvalTests(ITestOutputHelper output)
{
    [LiveChatEvalFact]
    public async Task Candidates_name_the_fragment_that_states_a_fact()
    {
        var evals = EvalsDirectory();
        var cases = new DeserializerBuilder().WithNamingConvention(UnderscoredNamingConvention.Instance).Build()
            .Deserialize<List<ReciteCase>>(await File.ReadAllTextAsync(Path.Combine(evals, "fixtures", "recite-cases.yaml")));
        var results = new List<CaseResult>();
        foreach (var model in LiveChatEvalFactAttribute.Models())
        {
            var options = LiveChatEvalFactAttribute.Options();
            options.ChatModel = model;
            var chat = OpenAiCompatibleProvider.CreateChatModel(options);
            for (var run = 1; run <= (LiveChatEvalFactAttribute.Runs() ?? 1); run++)
            {
                foreach (var evalCase in cases)
                {
                    var header = RecitePrompt.Header(evalCase.Entity, evalCase.Aliases, evalCase.Key, evalCase.Value);
                    var reply = await chat.CompleteAsync(RecitePrompt.Prompt(header, evalCase.Fragments), CancellationToken.None);
                    var named = reply.IsSuccess ? RecitePrompt.Parse(reply.Value.Text) : null;
                    var result = new CaseResult(
                        model, run, evalCase.Id, named == evalCase.Expected, evalCase.Expected, named, reply.IsSuccess ? reply.Value.Text : reply.Error!.Code);
                    results.Add(result);
                    output.WriteLine($"{model} run {run} {evalCase.Id}: {(result.Pass ? "pass" : "FAIL " + result.Reply)}");
                }
            }
        }

        var date = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var summary = new
        {
            Date = date,
            Provider = LiveChatEvalFactAttribute.Provider(),
            PromptVersion = RecitePrompt.Version,
            Passed = results.Count(result => result.Pass),
            Answers = results.Count,
            Results = results
        };
        await File.WriteAllTextAsync(
            Path.Combine(evals, "runs", $"06b-recite-{LiveChatEvalFactAttribute.Provider()}.json"),
            JsonSerializer.Serialize(summary, RunJson) + "\n");
    }

    private static readonly JsonSerializerOptions RunJson = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static string EvalsDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "tests", "evals");
            if (File.Exists(Path.Combine(candidate, "fixtures", "recite-cases.yaml")))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("tests/evals/fixtures/recite-cases.yaml was not found above the test output directory.");
    }

    private sealed record CaseResult(string Model, int Run, string Id, bool Pass, int Expected, int? Named, string Reply);

    private sealed class ReciteCase
    {
        public string Id { get; set; } = "";
        public string Entity { get; set; } = "";
        public List<string> Aliases { get; set; } = [];
        public string Key { get; set; } = "";
        public string Value { get; set; } = "";
        public int Expected { get; set; }
        public List<string> Fragments { get; set; } = [];
    }
}
