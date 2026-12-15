using System.Text.Json.Serialization;
using Api.Modules.Sources.Application;

namespace Api.Modules.State.Application;

public sealed record StateEntityListDto(IReadOnlyList<StateEntityDto> Entities);

/// <param name="Facts">Current facts by key, then superseded ones, latest session first.</param>
public sealed record StateEntityDto(
    string Id,
    StateEntityKindDto Kind,
    string Name,
    IReadOnlyList<string> Aliases,
    IReadOnlyList<StateFactDto> Facts,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <param name="Current">False for a fact superseded by another with the same key.</param>
/// <param name="Edited">Whether the GM changed its key or value; the citation is still the proposal's.</param>
/// <param name="Review">Why the fact needs review, or null.</param>
public sealed record StateFactDto(
    string Id,
    string Key,
    string Value,
    int SessionNumber,
    KnowledgeStatusDto KnowledgeStatus,
    bool Current,
    bool Edited,
    StateFactReviewDto? Review,
    StateCitationDto Citation,
    DateTimeOffset AcceptedAt);

/// <param name="Found">False when no fragment of the source's current version states the fact, which stays flagged.</param>
public sealed record RecitedStateFactDto(StateFactDto Fact, bool Found);

/// <summary>The fragment as it was read, and whether its source is still the same.</summary>
public sealed record StateCitationDto(
    string SourceId,
    string SourceTitle,
    IReadOnlyList<string> HeadingPath,
    int StartLine,
    int EndLine,
    string Text,
    StateCitationSourceStateDto SourceState);

public sealed record StateProposalListDto(IReadOnlyList<StateProposalDto> Proposals);

/// <param name="MatchedEntity">The entity it seems to be about.</param>
/// <param name="PreviousValue">That entity's current value for the key.</param>
public sealed record StateProposalDto(
    string Id,
    string EntityName,
    StateEntityKindDto Kind,
    string Key,
    string Value,
    StateEntityReferenceDto? MatchedEntity,
    string? PreviousValue,
    int SessionNumber,
    KnowledgeStatusDto KnowledgeStatus,
    StateCitationDto Citation,
    DateTimeOffset CreatedAt);

public sealed record StateEntityReferenceDto(string Id, string Name);

[JsonConverter(typeof(JsonStringEnumConverter<StateEntityKindDto>))]
public enum StateEntityKindDto
{
    [JsonStringEnumMemberName("npc")] Npc,
    [JsonStringEnumMemberName("place")] Place,
    [JsonStringEnumMemberName("faction")] Faction,
    [JsonStringEnumMemberName("item")] Item
}

[JsonConverter(typeof(JsonStringEnumConverter<StateFactReviewDto>))]
public enum StateFactReviewDto
{
    [JsonStringEnumMemberName("source_updated")] SourceUpdated,
    [JsonStringEnumMemberName("source_removed")] SourceRemoved
}

[JsonConverter(typeof(JsonStringEnumConverter<StateCitationSourceStateDto>))]
public enum StateCitationSourceStateDto
{
    [JsonStringEnumMemberName("available")] Available,
    [JsonStringEnumMemberName("updated")] Updated,
    [JsonStringEnumMemberName("removed")] Removed
}
