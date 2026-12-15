using Api.Common.Ai;
using Api.Modules.Sources.Application.PublishedSources;
using Api.Modules.State.Application.Proposing;
using Api.Modules.State.Application.StateEvents;
using Api.Modules.State.Domain;
using Api.SharedKernel;
using MediatR;
using Microsoft.Extensions.Options;

namespace Api.Modules.State.Application.ReciteStateFact;

/// <summary>
/// Re-citar: asks the chat model which fragment of the source's current version states the fact (US-08.7; `05`). The model
/// is called without any lock or transaction.
/// </summary>
public sealed class ReciteStateFactHandler(
    StateLookup lookup,
    IStateQueries queries,
    IStateReviewRepository state,
    ISender sender,
    IChatModel chatModel,
    StateView view,
    IStateEvents events,
    IOptions<AiOptions> aiOptions,
    IOptions<StateProposalOptions> options,
    TimeProvider timeProvider) : IRequestHandler<ReciteStateFactCommand, Result<RecitedStateFactDto>>
{
    public async Task<Result<RecitedStateFactDto>> Handle(ReciteStateFactCommand command, CancellationToken cancellationToken)
    {
        var key = await lookup.FindKeyAsync(command.CampaignId, StateId.Fact, command.FactId, cancellationToken);
        if (!key.IsSuccess)
        {
            return key.Error!;
        }

        var (campaignId, factId) = key.Value;
        var fact = (await queries.GetFactsAsync(campaignId, cancellationToken)).FirstOrDefault(candidate => candidate.Id == factId);
        var entity = (await queries.GetEntitiesAsync(campaignId, cancellationToken)).FirstOrDefault(candidate => candidate.Id == fact?.EntityId);
        if (fact is null || entity is null)
        {
            return StateId.Fact.NotFound;
        }

        var published = (await sender.Send(new GetPublishedSourceQuery(campaignId, fact.SourceId), cancellationToken)).Value;
        if (published is null || fact.ReviewAgainst(published.VersionId) != StateFactReview.SourceUpdated)
        {
            return StateErrors.FactNotUpdated;
        }

        if (published.Bytes > ProposableSource.MaxBytes)
        {
            return StateErrors.SourceTooLarge;
        }

        var chunks = (await sender.Send(new GetPublishedFragmentsQuery(campaignId, fact.SourceId), cancellationToken)).Value;
        var fragment = await FindFragmentAsync(RecitePrompt.Build(chunks, entity, fact, aiOptions.Value.ChatContextTokens), cancellationToken);
        if (!fragment.IsSuccess)
        {
            return fragment.Error!;
        }

        var found = fragment.Value is { } stated
            && await MoveCitationAsync(fact, chunks[0].SourceVersionId, stated, cancellationToken);
        var read = await view.FindFactAsync(campaignId, factId, cancellationToken);
        return read.IsSuccess ? new RecitedStateFactDto(read.Value, found) : read.Error!;
    }

    /// <summary>The first fragment the model names, reading batch by batch; null when none states the fact.</summary>
    private async Task<Result<CitedFragment?>> FindFragmentAsync(IReadOnlyList<ReciteBatch> batches, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(options.Value.ReciteTimeout, timeProvider);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
        foreach (var batch in batches)
        {
            var reply = await CompleteAsync(batch.Prompt, deadline.Token, cancellationToken);
            if (!reply.IsSuccess)
            {
                return reply.Error!;
            }

            if (RecitePrompt.Parse(reply.Value.Text) is not { } number)
            {
                return AiErrors.InvalidResponse;
            }

            if (number >= 1 && number <= batch.Fragments.Count)
            {
                return batch.Fragments[number - 1];
            }
        }

        return Result<CitedFragment?>.Success(null);
    }

    private async Task<Result<ChatReply>> CompleteAsync(ChatPrompt prompt, CancellationToken deadline, CancellationToken cancellationToken)
    {
        try
        {
            return await chatModel.CompleteAsync(prompt, deadline);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return AiErrors.Unavailable;
        }
    }

    /// <summary>False, changing nothing, when the fact or its source changed while the model was reading.</summary>
    private async Task<bool> MoveCitationAsync(StateFact read, Guid versionId, CitedFragment fragment, CancellationToken cancellationToken)
    {
        await state.LockAsync(read.CampaignId, cancellationToken);
        var fact = await state.FindFactAsync(read.CampaignId, read.Id, cancellationToken);
        var published = await sender.Send(new GetPublishedSourceQuery(read.CampaignId, read.SourceId), cancellationToken);
        if (fact is null || fact.Key != read.Key || fact.Value != read.Value || published.Value?.VersionId != versionId)
        {
            await state.ReleaseAsync(cancellationToken);
            return false;
        }

        fact.Recite(versionId, fragment, timeProvider.GetUtcNow());
        await state.SaveAsync(cancellationToken);
        events.Changed(read.CampaignId, sourceId: null);
        return true;
    }
}

public sealed record ReciteStateFactCommand(string CampaignId, string FactId) : IRequest<Result<RecitedStateFactDto>>;
