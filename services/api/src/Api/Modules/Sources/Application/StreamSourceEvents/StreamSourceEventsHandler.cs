using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Api.Modules.Sources.Application.Notion;
using Api.Modules.Sources.Application.SourceEvents;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.Sources.Application.StreamSourceEvents;

/// <summary>
/// Resolves each signal to the current state when it is written, so a burst of changes never sends stale data: a source
/// removed in between is reported as removed, and a Notion run signal sends the campaign's latest run (`06`).
/// </summary>
public sealed class StreamSourceEventsHandler(
    SourceLookup lookup,
    ISourceEventStream stream,
    ISourceQueries sources,
    INotionSyncEventStream notionStream,
    INotionQueries notion)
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
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // One slot: a pump waits while the stream writes, so a slow client still makes the source subscription fall
        // behind and close, as ADR-010 requires; Notion signals coalesce in their hub.
        var pending = Channel.CreateBounded<SourceSignal?>(new BoundedChannelOptions(1) { SingleReader = true });
        var sourcePump = PumpAsync(stream.SubscribeAsync(campaignId, stop.Token), pending.Writer, endsTheStream: true, stop.Token);
        var notionPump = PumpAsync(
            notionStream.SubscribeAsync(campaignId, stop.Token).Select(_ => (SourceSignal?)null),
            pending.Writer,
            endsTheStream: false,
            stop.Token);
        try
        {
            await foreach (var signal in pending.Reader.ReadAllAsync(cancellationToken))
            {
                if (signal is null)
                {
                    if (await notion.LastRunAsync(campaignId, cancellationToken) is { } run)
                    {
                        yield return SourceEventMessage.NotionSyncChanged(run);
                    }

                    continue;
                }

                var current = signal.IsRemoval
                    ? null
                    : await sources.GetAsync(signal.Source.CampaignId, signal.Source.SourceId, cancellationToken);

                yield return current is null
                    ? SourceEventMessage.Removed(signal.Source)
                    : SourceEventMessage.Changed(current);
            }
        }
        finally
        {
            await stop.CancelAsync();
            await Task.WhenAll(sourcePump, notionPump);
        }
    }

    /// <summary>
    /// Forwards one subscription's signals. When the source subscription ends (it fell behind), the stream ends with it,
    /// so the client reconnects and reloads; a failure ends the stream with that failure.
    /// </summary>
    private static async Task PumpAsync(
        IAsyncEnumerable<SourceSignal?> signals, ChannelWriter<SourceSignal?> writer, bool endsTheStream, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var signal in signals.WithCancellation(cancellationToken))
            {
                await writer.WriteAsync(signal, cancellationToken);
            }

            if (endsTheStream)
            {
                writer.TryComplete();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            writer.TryComplete(exception);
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
    public const string NotionSyncChangedEvent = "notion-sync-changed";

    public static SourceEventMessage Changed(SourceDto source) => new(ChangedEvent, source);

    public static SourceEventMessage NotionSyncChanged(NotionSyncRunDto run) => new(NotionSyncChangedEvent, run);

    public static SourceEventMessage Removed(SourceKey source) =>
        new(RemovedEvent, new SourceRemovedEventDto(CanonicalUuid.Format(source.SourceId), CanonicalUuid.Format(source.CampaignId)));
}

public sealed record SourceRemovedEventDto(string Id, string CampaignId);
