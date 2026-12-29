using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Api.Modules.Sources.Application.Notion;
using Api.SharedKernel;
using Microsoft.Extensions.Options;

namespace Api.Modules.Sources.Infrastructure.Notion;

/// <summary>
/// Notion's REST API behind <see cref="INotionReader"/> (`06`, External integrations): pinned version, the
/// installation's rate, per-request timeouts and retries for transient failures. Response bodies are parsed by
/// <see cref="NotionJson"/> and never logged.
/// </summary>
public sealed partial class NotionApiClient(
    HttpClient http,
    IOptions<NotionOptions> options,
    NotionRateGate gate,
    TimeProvider timeProvider) : INotionReader
{
    public const string Version = "2026-12-01";
    public static readonly Uri BaseAddress = new("https://api.notion.com/v1/");
    private const int PageSize = 100;

    public async Task<Result<NotionPage>> GetPageAsync(string pageId, CancellationToken cancellationToken)
    {
        var page = await SendAsync(HttpMethod.Get, $"pages/{Escape(pageId)}", null, cancellationToken);
        if (page.IsSuccess)
        {
            var parsed = await ParseAsync(page.Value, json => NotionJson.Page(json.RootElement), cancellationToken);
            return parsed.IsSuccess ? await CompletePropertiesAsync(parsed.Value, cancellationToken) : parsed.Error!;
        }

        // Notion answers a database id on the pages route with an error; telling them apart costs one request.
        if (page.Error == NotionErrors.NotAccessible || page.Error == NotionErrors.Rejected)
        {
            var database = await SendAsync(HttpMethod.Get, $"databases/{Escape(pageId)}", null, cancellationToken);
            if (database.IsSuccess)
            {
                database.Value.Dispose();
                return NotionErrors.NotAPage;
            }
        }

        return page.Error!;
    }

    public async Task<Result<IReadOnlyList<NotionBlock>>> GetBlocksAsync(string pageId, CancellationToken cancellationToken)
    {
        var blocks = await ListChildrenAsync(pageId, cancellationToken);
        if (!blocks.IsSuccess)
        {
            return blocks.Error!;
        }

        var tree = new List<NotionBlock>(blocks.Value.Count);
        foreach (var (block, hasChildren) in blocks.Value)
        {
            if (!hasChildren || block.Type is "child_page" or "child_database")
            {
                tree.Add(block);
                continue;
            }

            var children = await GetBlocksAsync(block.Id, cancellationToken);
            if (children.IsSuccess)
            {
                tree.Add(block with { Children = children.Value });
            }
            else if (block.Type == "synced_block" && children.Error == NotionErrors.NotAccessible)
            {
                // A copy whose original is not shared with the integration (`03`).
                tree.Add(block with { Unreadable = true });
            }
            else
            {
                return children.Error!;
            }
        }

        return tree;
    }

    public async Task<Result<IReadOnlyList<string>>> GetDataSourcesAsync(string databaseId, CancellationToken cancellationToken)
    {
        var database = await SendAsync(HttpMethod.Get, $"databases/{Escape(databaseId)}", null, cancellationToken);
        return database.IsSuccess
            ? await ParseAsync(database.Value, json => NotionJson.DataSourceIds(json.RootElement), cancellationToken)
            : database.Error!;
    }

    public async Task<Result<IReadOnlyList<NotionPage>>> QueryDataSourceAsync(string dataSourceId, CancellationToken cancellationToken)
    {
        // On 2026-12-01 a query returns only the title unless each property is asked for (`06`, the spike).
        var schema = await SendAsync(HttpMethod.Get, $"data_sources/{Escape(dataSourceId)}", null, cancellationToken);
        if (!schema.IsSuccess)
        {
            return schema.Error!;
        }

        var properties = await ParseAsync(schema.Value, json => NotionJson.ReadPropertyNames(json.RootElement), cancellationToken);
        if (!properties.IsSuccess)
        {
            return properties.Error!;
        }

        var filter = string.Concat(properties.Value.Select((name, index) => $"{(index == 0 ? "?" : "&")}filter_properties={Uri.EscapeDataString(name)}"));
        var rows = new List<NotionPage>();
        string? cursor = null;
        do
        {
            var body = new Dictionary<string, object> { ["page_size"] = PageSize, ["result_type"] = "page" };
            if (cursor is not null)
            {
                body["start_cursor"] = cursor;
            }

            var response = await SendAsync(HttpMethod.Post, $"data_sources/{Escape(dataSourceId)}/query{filter}", body, cancellationToken);
            if (!response.IsSuccess)
            {
                return response.Error!;
            }

            var page = await ParseAsync(response.Value, json => NotionJson.Query(json.RootElement), cancellationToken);
            if (!page.IsSuccess)
            {
                return page.Error!;
            }

            if (page.Value.Incomplete)
            {
                // Notion stopped early (its result limit): the rows are not all known, so nothing may be removed.
                return NotionErrors.Unavailable;
            }

            foreach (var row in page.Value.Items)
            {
                var complete = await CompletePropertiesAsync(row, cancellationToken);
                if (!complete.IsSuccess)
                {
                    return complete.Error!;
                }

                rows.Add(complete.Value);
            }

            cursor = page.Value.NextCursor;
        }
        while (cursor is not null);

        return rows;
    }

    private async Task<Result<IReadOnlyList<(NotionBlock Block, bool HasChildren)>>> ListChildrenAsync(string blockId, CancellationToken cancellationToken)
    {
        var blocks = new List<(NotionBlock, bool)>();
        string? cursor = null;
        do
        {
            var query = $"blocks/{Escape(blockId)}/children?page_size={PageSize}" + (cursor is null ? "" : $"&start_cursor={Uri.EscapeDataString(cursor)}");
            var response = await SendAsync(HttpMethod.Get, query, null, cancellationToken);
            if (!response.IsSuccess)
            {
                return response.Error!;
            }

            var page = await ParseAsync(response.Value, json => NotionJson.List(json.RootElement, NotionJson.Block), cancellationToken);
            if (!page.IsSuccess)
            {
                return page.Error!;
            }

            blocks.AddRange(page.Value.Items);
            cursor = page.Value.NextCursor;
        }
        while (cursor is not null);

        return blocks;
    }

    /// <summary>Reads whole the properties Notion returned cut (<c>has_more</c>): long relations and texts with many mentions.</summary>
    private async Task<Result<NotionPage>> CompletePropertiesAsync(NotionJson.ParsedPage page, CancellationToken cancellationToken)
    {
        var title = page.Page.Title;
        if (page.CutTitleId is { } titleId)
        {
            var whole = await ReadWholeAsync(page.Page.Id, titleId, new NotionTextValue([]), cancellationToken);
            if (!whole.IsSuccess)
            {
                return whole.Error!;
            }

            title = string.Concat(((NotionTextValue)whole.Value).Text.Select(text => text.PlainText));
        }

        var properties = new List<NotionProperty>(page.Properties.Count);
        foreach (var property in page.Properties)
        {
            if (property.CutPropertyId is not { } propertyId)
            {
                properties.Add(property.Property);
                continue;
            }

            var whole = await ReadWholeAsync(page.Page.Id, propertyId, property.Property.Value, cancellationToken);
            if (!whole.IsSuccess)
            {
                return whole.Error!;
            }

            properties.Add(new NotionProperty(property.Property.Name, whole.Value));
        }

        return page.Page with { Title = title, Properties = properties };
    }

    private async Task<Result<NotionPropertyValue>> ReadWholeAsync(string pageId, string propertyId, NotionPropertyValue cut, CancellationToken cancellationToken)
    {
        if (!PropertyId().IsMatch(propertyId))
        {
            return NotionErrors.Failed;
        }

        var items = new List<JsonElement>();
        var documents = new List<JsonDocument>();
        try
        {
            string? cursor = null;
            do
            {
                // Notion returns property ids already percent-encoded (`%3AUPp`), as they go in the path.
                var path = $"pages/{Escape(pageId)}/properties/{propertyId}?page_size={PageSize}"
                    + (cursor is null ? "" : $"&start_cursor={Uri.EscapeDataString(cursor)}");
                var response = await SendAsync(HttpMethod.Get, path, null, cancellationToken);
                if (!response.IsSuccess)
                {
                    return response.Error!;
                }

                documents.Add(response.Value);
                var root = response.Value.RootElement;
                if (!root.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
                {
                    return NotionErrors.Failed;
                }

                items.AddRange(results.EnumerateArray());
                cursor = NotionJson.NextCursor(root);
            }
            while (cursor is not null);

            return NotionJson.PropertyItems(cut, items);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return NotionErrors.Failed;
        }
        finally
        {
            documents.ForEach(document => document.Dispose());
        }
    }

    private static async Task<Result<T>> ParseAsync<T>(JsonDocument document, Func<JsonDocument, T> parse, CancellationToken cancellationToken)
    {
        await Task.CompletedTask.WaitAsync(cancellationToken);
        using (document)
        {
            try
            {
                return parse(document);
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
            {
                return NotionErrors.Failed;
            }
        }
    }

    private async Task<Result<JsonDocument>> SendAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.IsConfigured)
        {
            return NotionErrors.NotConfigured;
        }

        for (var attempt = 0; ; attempt++)
        {
            await gate.WaitAsync(cancellationToken);
            TimeSpan? retryAfter = null;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(settings.Timeout);
                try
                {
                    using var request = new HttpRequestMessage(method, path);
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.Token);
                    request.Headers.Add("Notion-Version", Version);
                    if (body is not null)
                    {
                        request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
                    }

                    using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                    switch (response.StatusCode)
                    {
                        case HttpStatusCode.OK:
                            try
                            {
                                await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
                                return await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);
                            }
                            catch (JsonException)
                            {
                                return NotionErrors.Failed;
                            }

                        case HttpStatusCode.Unauthorized:
                            return NotionErrors.Unauthorized;
                        case HttpStatusCode.Forbidden or HttpStatusCode.NotFound:
                            return NotionErrors.NotAccessible;
                        case HttpStatusCode.BadRequest:
                            return NotionErrors.Rejected;
                        case HttpStatusCode.TooManyRequests:
                            retryAfter = RetryAfter(response);
                            break;
                        case >= HttpStatusCode.InternalServerError:
                            break;
                        default:
                            return NotionErrors.Failed;
                    }
                }
                catch (Exception exception) when (exception is HttpRequestException or IOException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
                {
                    // A timeout or a network failure, also one that cuts a body short: transient.
                }
            }

            if (attempt >= settings.MaxRetries)
            {
                return NotionErrors.Unavailable;
            }

            var backoff = settings.RetryBaseDelay * Math.Pow(2, attempt);
            await Task.Delay(retryAfter ?? backoff, timeProvider, cancellationToken);
        }
    }

    private TimeSpan? RetryAfter(HttpResponseMessage response) =>
        response.Headers.RetryAfter switch
        {
            { Delta: { } delta } => delta,
            { Date: { } date } => date - timeProvider.GetUtcNow() is var wait && wait > TimeSpan.Zero ? wait : TimeSpan.Zero,
            _ => null
        };

    private static string Escape(string id) => Uri.EscapeDataString(id);

    /// <summary>A property id as Notion sends it: percent-encoded, so it can go in a path unescaped, but never with /, ? or #.</summary>
    [GeneratedRegex(@"\A[A-Za-z0-9%._~!$&'()*+,;=:@-]+\z")]
    private static partial Regex PropertyId();
}
