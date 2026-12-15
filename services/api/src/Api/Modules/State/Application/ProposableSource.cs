using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.PublishedSources;
using Api.Modules.State.Domain;

namespace Api.Modules.State.Application;

/// <summary>Which published sources may propose changes to the state (US-08).</summary>
public static class ProposableSource
{
    /// <summary>Automatic runs stop here: a larger source can spend the daily allowance Chat shares (`05`, Cost).</summary>
    public const int MaxAutomaticBytes = 50 * 1024;

    /// <summary>The source as a run reads it; null unless it is occurred or canon and has a session number.</summary>
    public static ProposalSource? From(PublishedSource source) =>
        source.SessionNumber is { } session && Status(source.KnowledgeStatus) is { } status
            ? new ProposalSource(source.CampaignId, source.SourceId, source.VersionId, session, status)
            : null;

    public static bool ProposesAutomatically(PublishedSource source) => source.Bytes <= MaxAutomaticBytes && From(source) is not null;

    private static StateKnowledgeStatus? Status(KnowledgeStatusDto status) => status switch
    {
        KnowledgeStatusDto.Occurred => StateKnowledgeStatus.Occurred,
        KnowledgeStatusDto.Canon => StateKnowledgeStatus.Canon,
        _ => null
    };
}
