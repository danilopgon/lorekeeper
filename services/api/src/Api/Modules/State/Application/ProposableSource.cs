using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.PublishedSources;
using Api.Modules.State.Domain;

namespace Api.Modules.State.Application;

/// <summary>Which published sources may propose changes to the state (US-08).</summary>
public static class ProposableSource
{
    /// <summary>Automatic runs stop here: a larger source can spend the daily allowance Chat shares (`05`, Cost).</summary>
    public const int MaxAutomaticBytes = 50 * 1024;

    /// <summary>No run reads a larger source: it could cost more than a whole day's free allowance and never finish (`05`, Cost).</summary>
    public const int MaxBytes = 200 * 1024;

    private const int BytesPerBatch = 5_500;
    private const int NeuronsPerBatch = 130;

    /// <summary>About what a run of a text this size costs in a campaign with no state yet (`05`, Cost).</summary>
    public static int EstimateNeurons(int bytes) => (bytes + BytesPerBatch - 1) / BytesPerBatch * NeuronsPerBatch;

    public static bool HasProposableStatus(KnowledgeStatusDto status) => Status(status) is not null;

    /// <summary>Whether the GM may ask for proposals from a published source, or why not (`06`).</summary>
    public static StateProposableDto Evaluate(PublishedSource source) =>
        !HasProposableStatus(source.KnowledgeStatus) ? StateProposableDto.No
        : source.SessionNumber is null ? StateProposableDto.NoSession
        : source.Bytes > MaxBytes ? StateProposableDto.TooLarge
        : StateProposableDto.Yes;

    /// <summary>The source as a run reads it; null unless it is occurred or canon and has a session number.</summary>
    public static ProposalSource? From(PublishedSource source) =>
        source.SessionNumber is { } session && Status(source.KnowledgeStatus) is { } status
            ? new ProposalSource(source.CampaignId, source.SourceId, source.VersionId, session, status)
            : null;

    public static bool ProposesAutomatically(PublishedSource source) =>
        source.ProposesAutomatically && source.Bytes <= MaxAutomaticBytes && From(source) is not null;

    private static StateKnowledgeStatus? Status(KnowledgeStatusDto status) => status switch
    {
        KnowledgeStatusDto.Occurred => StateKnowledgeStatus.Occurred,
        KnowledgeStatusDto.Canon => StateKnowledgeStatus.Canon,
        _ => null
    };
}
