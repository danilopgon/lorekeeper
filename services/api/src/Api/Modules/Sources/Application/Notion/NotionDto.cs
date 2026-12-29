using System.Text.Json.Serialization;

namespace Api.Modules.Sources.Application.Notion;

/// <summary>A campaign's Notion connection (`06`, <c>NotionDto</c>); the token itself is never returned.</summary>
public sealed record NotionDto(
    bool TokenConfigured,
    NotionRootDto? Root,
    int SourceCount,
    NotionSyncRunDto? LastRun,
    IReadOnlyList<NotionExclusionDto> Excluded)
{
    public static NotionDto From(bool tokenConfigured, NotionOverview overview) =>
        new(tokenConfigured, overview.Root, overview.SourceCount, overview.LastRun, overview.Excluded);
}

public sealed record NotionRootDto(string PageId, string Title, string Url);

public sealed record NotionExclusionDto(string NotionPageId, string Title);

public sealed record NotionSyncRunDto(
    string Id,
    NotionSyncRunStateDto State,
    bool Incomplete,
    int PagesFound,
    int PagesRead,
    int Created,
    int Updated,
    int Unchanged,
    int Removed,
    int Excluded,
    int Empty,
    IReadOnlyList<NotionSyncWarningDto> Warnings,
    string? ErrorCode,
    int Attempts,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt);

/// <param name="Detail">Counts per unsupported block type; null except for <c>unsupported_blocks</c>.</param>
public sealed record NotionSyncWarningDto(string NotionPageId, string Title, string Kind, IReadOnlyDictionary<string, int>? Detail);

[JsonConverter(typeof(JsonStringEnumConverter<NotionSyncRunStateDto>))]
public enum NotionSyncRunStateDto
{
    [JsonStringEnumMemberName("queued")] Queued,
    [JsonStringEnumMemberName("reading")] Reading,
    [JsonStringEnumMemberName("applying")] Applying,
    [JsonStringEnumMemberName("succeeded")] Succeeded,
    [JsonStringEnumMemberName("failed")] Failed
}
