using Api.Common.Ai;
using Api.Modules.Sources.Application.PublishedSources;
using Api.Modules.State.Application.Proposing;
using Api.Modules.State.Domain;
using Api.SharedKernel;
using MediatR;
using Microsoft.Extensions.Options;

namespace Api.Modules.State.Application.ProposeStateChanges;

/// <summary>
/// One claimed run (`05`, State proposals): reads the published version batch by batch and stores what it proposes at
/// the end, so a failed run stores nothing. The model is called without any lock or transaction.
/// </summary>
public sealed class ProposeStateChangesHandler(
    ISender sender,
    IStateProposalRepository proposals,
    IChatModel chatModel,
    IOptions<AiOptions> aiOptions,
    IOptions<StateProposalOptions> options,
    TimeProvider timeProvider) : IRequestHandler<ProposeStateChangesCommand, Result<ProposeStateChangesOutcome>>
{
    /// <summary>The most fact keys a prompt lists (`05`, Input).</summary>
    private const int MaxKeys = 50;

    public async Task<Result<ProposeStateChangesOutcome>> Handle(ProposeStateChangesCommand command, CancellationToken cancellationToken)
    {
        var claim = command.Run;
        var source = await ReadSourceAsync(claim, cancellationToken);
        var read = await sender.Send(new GetPublishedFragmentsQuery(claim.CampaignId, claim.SourceId), cancellationToken);
        var fragments = read.Value;
        if (source is null || fragments.Count == 0 || fragments[0].SourceVersionId != claim.SourceVersionId)
        {
            return await DiscardAsync(claim, cancellationToken);
        }

        var knowledge = await proposals.GetKnowledgeAsync(claim.CampaignId, claim.SourceId, cancellationToken);
        var mentioned = MentionedEntities.In(string.Join('\n', fragments.Select(fragment => fragment.Text)), knowledge.Entities);
        var keys = knowledge.KeysByUse().Take(MaxKeys).ToList();

        var changes = new List<ProposedChange>();
        var invalid = 0;
        var batches = ProposalBatches.Build(fragments, source, mentioned, keys, aiOptions.Value.ChatContextTokens);
        foreach (var batch in batches)
        {
            if (!await proposals.RenewAsync(claim, timeProvider.GetUtcNow() + options.Value.Lease, cancellationToken))
            {
                return ProposeStateChangesOutcome.Discarded;
            }

            var reply = await chatModel.CompleteAsync(batch.Prompt, cancellationToken);
            if (!reply.IsSuccess)
            {
                return reply.Error!;
            }

            if (ProposalReply.Parse(reply.Value.Text, batch.Fragments) is not { } parsed)
            {
                return AiErrors.InvalidResponse;
            }

            changes.AddRange(parsed.Changes);
            invalid += parsed.Invalid;
        }

        // The GM may have corrected the source's session or status, or decided proposals, while the model was reading.
        if (await ReadSourceAsync(claim, cancellationToken) is not { } current)
        {
            return await DiscardAsync(claim, cancellationToken);
        }

        knowledge = await proposals.GetKnowledgeAsync(claim.CampaignId, claim.SourceId, cancellationToken);
        var now = timeProvider.GetUtcNow();
        var resolution = ProposalResolution.Resolve(changes, batches[0].OfferedEntities, knowledge, current, now);
        if (!await proposals.CompleteAsync(claim, current, resolution.Proposals, now, cancellationToken))
        {
            return ProposeStateChangesOutcome.Discarded;
        }

        StateProposalTelemetry.Read(resolution.Proposals.Count, resolution.Repeated, invalid);
        return ProposeStateChangesOutcome.Completed;
    }

    /// <summary>The run's version with its source's metadata, or null when it is not published any more or may not propose.</summary>
    private async Task<ProposalSource?> ReadSourceAsync(ClaimedProposalRun claim, CancellationToken cancellationToken)
    {
        var published = await sender.Send(new GetPublishedSourceQuery(claim.CampaignId, claim.SourceId), cancellationToken);
        return published.Value is { } source && source.VersionId == claim.SourceVersionId ? ProposableSource.From(source) : null;
    }

    private async Task<ProposeStateChangesOutcome> DiscardAsync(ClaimedProposalRun claim, CancellationToken cancellationToken)
    {
        await proposals.DiscardAsync(claim, cancellationToken);
        return ProposeStateChangesOutcome.Discarded;
    }
}

public sealed record ProposeStateChangesCommand(ClaimedProposalRun Run) : IRequest<Result<ProposeStateChangesOutcome>>;

public enum ProposeStateChangesOutcome
{
    Completed,

    /// <summary>The version is gone or may not propose any more, or another worker took the run; nothing was stored.</summary>
    Discarded
}
