using System.Text.Json.Serialization;
using Api.Modules.Sources.Application;

namespace Api.Modules.Chat.Application;

public sealed record ChatThreadSummaryDto(
    string Id,
    string CampaignId,
    string? Title,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastActivityAt);

public sealed record ChatThreadDto(
    string Id,
    string CampaignId,
    string? Title,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastActivityAt,
    IReadOnlyList<ChatTurnDto> Turns);

public sealed record ChatThreadListDto(IReadOnlyList<ChatThreadSummaryDto> Threads);

public sealed record ChatTurnDto(
    string Id,
    int Ordinal,
    string Question,
    ChatTurnStateDto State,
    string? Answer,
    ChatGroundingDto? Grounding,
    IReadOnlyList<ChatCitationDto> Citations,
    string? ErrorCode,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt);

public sealed record ChatCitationDto(
    string Id,
    int? Number,
    ChatCitationRoleDto Role,
    string SourceId,
    string SourceTitle,
    KnowledgeStatusDto KnowledgeStatus,
    int? SessionNumber,
    IReadOnlyList<string> HeadingPath,
    int StartLine,
    int EndLine,
    string Text);

[JsonConverter(typeof(JsonStringEnumConverter<ChatTurnStateDto>))]
public enum ChatTurnStateDto
{
    [JsonStringEnumMemberName("streaming")] Streaming,
    [JsonStringEnumMemberName("completed")] Completed,
    [JsonStringEnumMemberName("failed")] Failed
}

[JsonConverter(typeof(JsonStringEnumConverter<ChatGroundingDto>))]
public enum ChatGroundingDto
{
    [JsonStringEnumMemberName("cited")] Cited,
    [JsonStringEnumMemberName("limitation")] Limitation
}

[JsonConverter(typeof(JsonStringEnumConverter<ChatCitationRoleDto>))]
public enum ChatCitationRoleDto
{
    [JsonStringEnumMemberName("cited")] Cited,
    [JsonStringEnumMemberName("closest")] Closest
}
