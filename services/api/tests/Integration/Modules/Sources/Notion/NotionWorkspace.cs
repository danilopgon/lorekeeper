using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Api.Modules.Sources.Infrastructure.Notion;
using Microsoft.Extensions.Configuration;

namespace Integration.Modules.Sources.Notion;

/// <summary>
/// Runs only with <see cref="Variable"/> set to <c>1</c> and the synthetic workspace's secrets (`09`): the read token
/// and root under user-secrets id <c>lorekeeper</c>, the write token under <c>lorekeeper-notion-fixtures</c>.
/// </summary>
public sealed class NotionWorkspaceFactAttribute : FactAttribute
{
    public const string Variable = "LOREKEEPER_NOTION_TESTS";

    public NotionWorkspaceFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(Variable) != "1")
        {
            Skip = $"Set {Variable}=1 to run against the synthetic Notion workspace.";
        }
        else if (!NotionWorkspace.HasSecrets())
        {
            Skip = "Run tests/notion/setup-wizard.sh to store the Notion secrets (docs/09-delivery.md).";
        }
    }
}

/// <summary>
/// Seeds invented pages under the synthetic root with the write integration, which is never connected to real
/// pages (`09`). Values are read from user-secrets and never printed.
/// </summary>
public static class NotionWorkspace
{
    private static IConfiguration ReadSecrets() => new ConfigurationBuilder().AddUserSecrets("lorekeeper").Build();

    private static IConfiguration FixtureSecrets() => new ConfigurationBuilder().AddUserSecrets("lorekeeper-notion-fixtures").Build();

    public static bool HasSecrets() =>
        !string.IsNullOrWhiteSpace(ReadSecrets()["Notion:Token"])
        && !string.IsNullOrWhiteSpace(ReadSecrets()["Notion:TestRootPageId"])
        && !string.IsNullOrWhiteSpace(FixtureSecrets()["Notion:FixtureToken"]);

    public static string RootPageId => ReadSecrets()["Notion:TestRootPageId"]!;

    /// <summary>The API's read settings, as the installation configures them.</summary>
    public static NotionOptions ReadOptions() => new() { Token = ReadSecrets()["Notion:Token"] };

    public static NotionWriter Writer() => new(FixtureSecrets()["Notion:FixtureToken"]!);
}

/// <summary>The few write calls the seeder needs, throttled like the reader.</summary>
public sealed class NotionWriter : IDisposable
{
    private readonly HttpClient _http;
    private DateTimeOffset _next = DateTimeOffset.MinValue;

    public NotionWriter(string token)
    {
        _http = new HttpClient { BaseAddress = NotionApiClient.BaseAddress, Timeout = TimeSpan.FromSeconds(60) };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        _http.DefaultRequestHeaders.Add("Notion-Version", NotionApiClient.Version);
    }

    public static JsonObject Text(string content, bool bold = false) => new()
    {
        ["type"] = "text",
        ["text"] = new JsonObject { ["content"] = content },
        ["annotations"] = new JsonObject { ["bold"] = bold }
    };

    public static JsonObject Block(string type, JsonObject content) => new() { ["type"] = type, [type] = content };

    public static JsonObject Paragraph(string text) => Block("paragraph", new JsonObject { ["rich_text"] = new JsonArray(Text(text)) });

    public static JsonObject Rich(string type, string text, JsonArray? children = null)
    {
        var content = new JsonObject { ["rich_text"] = new JsonArray(Text(text)) };
        if (children is not null)
        {
            content["children"] = children;
        }

        return Block(type, content);
    }

    public async Task<string> PageAsync(string parentPageId, string title, params JsonObject[] children)
    {
        var body = new JsonObject
        {
            ["parent"] = new JsonObject { ["page_id"] = parentPageId },
            ["properties"] = new JsonObject { ["title"] = new JsonObject { ["title"] = new JsonArray(Text(title)) } },
            ["children"] = new JsonArray([.. children])
        };
        return Id(await SendAsync(HttpMethod.Post, "pages", body));
    }

    public async Task<string> RowAsync(string dataSourceId, JsonObject properties, params JsonObject[] children)
    {
        var body = new JsonObject
        {
            ["parent"] = new JsonObject { ["type"] = "data_source_id", ["data_source_id"] = dataSourceId },
            ["properties"] = properties,
            ["children"] = new JsonArray([.. children])
        };
        return Id(await SendAsync(HttpMethod.Post, "pages", body));
    }

    /// <returns>The database's first data source.</returns>
    public async Task<string> DatabaseAsync(string parentPageId, string title, JsonObject properties)
    {
        var body = new JsonObject
        {
            ["parent"] = new JsonObject { ["type"] = "page_id", ["page_id"] = parentPageId },
            ["is_inline"] = true,
            ["title"] = new JsonArray(Text(title)),
            ["initial_data_source"] = new JsonObject { ["properties"] = properties }
        };
        var database = await SendAsync(HttpMethod.Post, "databases", body);
        return database.GetProperty("data_sources")[0].GetProperty("id").GetString()!;
    }

    public async Task AppendAsync(string blockId, params JsonObject[] children) =>
        await SendAsync(HttpMethod.Patch, $"blocks/{blockId}/children", new JsonObject { ["children"] = new JsonArray([.. children]) });

    public async Task<IReadOnlyList<string>> ChildIdsAsync(string blockId) =>
        [.. (await SendAsync(HttpMethod.Get, $"blocks/{blockId}/children", null)).GetProperty("results").EnumerateArray()
            .Select(block => block.GetProperty("id").GetString()!)];

    public async Task TrashAsync(string pageId) =>
        await SendAsync(HttpMethod.Patch, $"pages/{pageId}", new JsonObject { ["in_trash"] = true });

    private async Task<JsonElement> SendAsync(HttpMethod method, string path, JsonObject? body)
    {
        for (var attempt = 0; ; attempt++)
        {
            var wait = _next - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait);
            }

            _next = DateTimeOffset.UtcNow.AddMilliseconds(350);
            using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
            using var response = await _http.SendAsync(request);
            if ((int)response.StatusCode == 429 && attempt < 5)
            {
                await Task.Delay(response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(1));
                continue;
            }

            if (!response.IsSuccessStatusCode)
            {
                // Status and Notion's error code only: the body may echo content.
                var code = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.TryGetProperty("code", out var found) ? found.GetString() : null;
                throw new InvalidOperationException($"Notion {method} {path.Split('/')[0]} answered {(int)response.StatusCode} {code}.");
            }

            return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
        }
    }

    private static string Id(JsonElement element) => element.GetProperty("id").GetString()!;

    public void Dispose() => _http.Dispose();
}
