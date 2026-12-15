using System.Text.Json.Serialization;

namespace Api.Modules.State.Application;

public sealed record StateSourceListDto(IReadOnlyList<StateSourceDto> Sources);

/// <summary>What Sources shows about a source's state proposals (`06`).</summary>
/// <param name="Automatic">Whether its published version is one that proposes on its own.</param>
/// <param name="EstimatedNeurons">The approximate cost of a run (`05`, Cost).</param>
/// <param name="Run">The published version's run.</param>
/// <param name="Pending">Its pending proposals that are not stale.</param>
public sealed record StateSourceDto(
    string SourceId,
    StateProposableDto Proposable,
    bool Automatic,
    int? PublishedBytes,
    int? EstimatedNeurons,
    StateRunDto? Run,
    int Pending);

public sealed record StateRunDto(StateRunStateDto State, string? ErrorCode, int Attempts);

[JsonConverter(typeof(JsonStringEnumConverter<StateProposableDto>))]
public enum StateProposableDto
{
    [JsonStringEnumMemberName("yes")] Yes,
    [JsonStringEnumMemberName("no")] No,
    [JsonStringEnumMemberName("no_session")] NoSession,
    [JsonStringEnumMemberName("not_published")] NotPublished,
    [JsonStringEnumMemberName("too_large")] TooLarge
}

[JsonConverter(typeof(JsonStringEnumConverter<StateRunStateDto>))]
public enum StateRunStateDto
{
    [JsonStringEnumMemberName("queued")] Queued,
    [JsonStringEnumMemberName("processing")] Processing,
    [JsonStringEnumMemberName("succeeded")] Succeeded,
    [JsonStringEnumMemberName("failed")] Failed
}
