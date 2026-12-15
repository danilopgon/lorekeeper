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
    IReadOnlyList<int> Contradiction,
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
    string Text,
    ChatCitedFactDto? Fact);

/// <summary>The accepted fact a citation stands for, as it was then (`06`); the rest of the citation is where it was accepted from.</summary>
public sealed record ChatCitedFactDto(string FactId, string Entity, string Key, string Value, bool Edited);

public sealed record AskChatQuestionRequest(string? Question);

/// <summary>The SSE events of asking or retrying (`06`); each carries the campaign and thread so a client can drop stale ones.</summary>
public static class ChatTurnEventNames
{
    public const string TurnStarted = "turn-started";
    public const string AnswerDelta = "answer-delta";
    public const string Citation = "citation";
    public const string TurnCompleted = "turn-completed";
    public const string TurnFailed = "turn-failed";
}

/// <summary>The turn as it starts: state <c>streaming</c> and no answer.</summary>
public sealed record ChatTurnStartedEventDto(string CampaignId, string ThreadId, ChatTurnDto Turn);

/// <summary>The next whole sentences of the answer, markers already renumbered.</summary>
public sealed record ChatAnswerDeltaEventDto(string CampaignId, string ThreadId, string TurnId, string Text);

/// <summary>Sent before the first delta that shows its number; closest fragments come before the turn completes.</summary>
public sealed record ChatCitationEventDto(string CampaignId, string ThreadId, string TurnId, ChatCitationDto Citation);

public sealed record ChatTurnCompletedEventDto(string CampaignId, string ThreadId, ChatTurnDto Turn);

public sealed record ChatTurnFailedEventDto(string CampaignId, string ThreadId, string TurnId, string ErrorCode);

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

/// <summary>A citation with its source as it is now (`06`): the kept text always shows, whatever happened to the source.</summary>
public sealed record ChatCitationViewDto(ChatCitationDto Citation, ChatCitationSourceStateDto SourceState, ChatCitationLocationDto? Current);

/// <summary>The chunk of the source's published version to link to.</summary>
public sealed record ChatCitationLocationDto(string SourceId, string ChunkId, int StartLine, int EndLine);

[JsonConverter(typeof(JsonStringEnumConverter<ChatCitationSourceStateDto>))]
public enum ChatCitationSourceStateDto
{
    [JsonStringEnumMemberName("available")] Available,
    [JsonStringEnumMemberName("updated")] Updated,
    [JsonStringEnumMemberName("removed")] Removed
}
