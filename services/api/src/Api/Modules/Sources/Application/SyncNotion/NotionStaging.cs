using System.Text.Json;
using Api.Modules.Sources.Application.Notion;
using Api.Modules.Sources.Domain;

namespace Api.Modules.Sources.Application.SyncNotion;

/// <summary>A warning of a sync run, as <c>NotionSyncRunDto.warnings</c> lists it (`06`).</summary>
/// <param name="Detail">Counts by block type for <c>unsupported_blocks</c>; null otherwise.</param>
public sealed record NotionSyncWarning(string NotionPageId, string Title, string Kind, IReadOnlyDictionary<string, int>? Detail = null);

/// <summary>How a page read by a sync is staged until the whole tree is known (`03`, NotionSyncRun).</summary>
public static class NotionStaging
{
    // jsonb stores an object's keys shortest first, so a value's "kind" may come back after its other keys.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { AllowOutOfOrderMetadataProperties = true };

    public static NotionStagedPage Stage(Guid runId, Guid campaignId, int ordinal, NotionReadPage page)
    {
        var body = page.Blocks is null ? null : NotionPageRenderer.RenderBody(page.Blocks);
        IReadOnlyList<string> warnings = body is { UnreadableSyncedBlock: true }
            ? [.. page.Warnings, NotionWarningKinds.SyncedBlockUnreadable]
            : page.Warnings;

        return NotionStagedPage.Create(
            runId,
            campaignId,
            ordinal,
            page.Id,
            page.ContainerId,
            page.ParentPageId,
            page.Title,
            body?.Text,
            JsonSerializer.Serialize(page.Properties, Json),
            JsonSerializer.Serialize(body?.Unsupported ?? new Dictionary<string, int>(), Json),
            JsonSerializer.Serialize(warnings.Distinct(StringComparer.Ordinal), Json));
    }

    public static IReadOnlyList<NotionProperty> Properties(NotionStagedPage page) =>
        JsonSerializer.Deserialize<List<NotionProperty>>(page.Properties, Json)
        ?? throw new InvalidOperationException("A staged page has no properties.");

    public static IReadOnlyDictionary<string, int> Unsupported(NotionStagedPage page) =>
        JsonSerializer.Deserialize<SortedDictionary<string, int>>(page.Unsupported, Json)
        ?? throw new InvalidOperationException("A staged page has no unsupported counts.");

    public static IReadOnlyList<string> Warnings(NotionStagedPage page) =>
        JsonSerializer.Deserialize<List<string>>(page.Warnings, Json)
        ?? throw new InvalidOperationException("A staged page has no warnings.");

    public static string SerializeWarnings(IEnumerable<NotionSyncWarning> warnings) => JsonSerializer.Serialize(warnings, Json);
}
