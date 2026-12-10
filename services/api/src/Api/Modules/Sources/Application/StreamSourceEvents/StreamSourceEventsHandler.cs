using System.Runtime.CompilerServices;
using Api.Modules.Sources.Application.SourceEvents;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.Sources.Application.StreamSourceEvents;

/// <summary>
/// Resolves each signal to the source's current state when it is written, so a burst of changes never
/// sends stale data; a source removed in between is reported as removed.
/// </summary>
public sealed class StreamSourceEventsHandler(SourceLookup lookup, ISourceEventStream stream, ISourceQueries sources)
    : IRequestHandler<StreamSourceEventsQuery, Result<IAsyncEnumerable<SourceEventMessage>>>
{
    public async Task<Result<IAsyncEnumerable<SourceEventMessage>>> Handle(StreamSourceEventsQuery query, CancellationToken cancellationToken)
    {
        var campaignId = await lookup.FindCampaignAsync(query.CampaignId, cancellationToken);
        if (!campaignId.IsSuccess)
        {
            return campaignId.Error!;
        }

        return Result<IAsyncEnumerable<SourceEventMessage>>.Success(ReadAsync(campaignId.Value, cancellationToken));
    }

    private async IAsyncEnumerable<SourceEventMessage> ReadAsync(Guid campaignId, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var signal in stream.SubscribeAsync(campaignId, cancellationToken))
        {
            var current = signal.IsRemoval
                ? null
                : await sources.GetAsync(signal.Source.CampaignId, signal.Source.SourceId, cancellationToken);

            yield return current is null
                ? SourceEventMessage.Removed(signal.Source)
                : SourceEventMessage.Changed(current);
        }
    }
}

/// <summary>The stream ends when the cancellation token passed to the sender is cancelled: the HTTP request's abort token.</summary>
public sealed record StreamSourceEventsQuery(string CampaignId) : IRequest<Result<IAsyncEnumerable<SourceEventMessage>>>;

/// <summary>One server-sent event: its name and its JSON payload (`06`).</summary>
public sealed record SourceEventMessage(string EventName, object Data)
{
    public const string ChangedEvent = "source-changed";
    public const string RemovedEvent = "source-removed";

    public static SourceEventMessage Changed(SourceDto source) => new(ChangedEvent, source);

    public static SourceEventMessage Removed(SourceKey source) =>
        new(RemovedEvent, new SourceRemovedEventDto(CanonicalUuid.Format(source.SourceId), CanonicalUuid.Format(source.CampaignId)));
}

public sealed record SourceRemovedEventDto(string Id, string CampaignId);
