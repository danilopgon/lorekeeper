using Api.Modules.Sources.Application.PublishedSources;
using Api.Modules.State.Application.StateEvents;
using Api.Modules.State.Domain;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.State.Application.ReviewStateProposal;


/// <summary>The GM accepts a proposal, perhaps corrected, for an existing entity or a new one (US-08.4, US-08.5).</summary>
public sealed class AcceptStateProposalHandler(
    StateLookup lookup, IStateReviewRepository state, ISender sender, StateView view, IStateEvents events, TimeProvider timeProvider)
    : IRequestHandler<AcceptStateProposalCommand, Result<StateEntityDto>>
{
    public async Task<Result<StateEntityDto>> Handle(AcceptStateProposalCommand command, CancellationToken cancellationToken)
    {
        var key = await lookup.FindKeyAsync(command.CampaignId, StateId.Proposal, command.ProposalId, cancellationToken);
        if (!key.IsSuccess)
        {
            return key.Error!;
        }

        var choice = EntityChoice.Parse(command.EntityId, command.EntityName, command.EntityKind);
        var factKey = StateInput.Key(command.Key);
        var value = StateInput.Value(command.Value);
        if (StateInput.Combine(choice.Error, factKey.Error, value.Error) is { } invalid)
        {
            return invalid;
        }

        // The entity is locked before the proposal, but the proposal's errors are answered first.
        var (campaignId, proposalId) = key.Value;
        var entity = choice.Value.ExistingId is { } existingId ? await state.LockEntityAsync(campaignId, existingId, cancellationToken) : null;
        var proposal = await state.LockProposalAsync(campaignId, proposalId, cancellationToken);
        var refused = await ProposalReview.FindRefusalAsync(sender, proposal, cancellationToken)
            ?? (choice.Value.ExistingId is not null && entity is null ? StateId.Entity.NotFound : null);
        if (refused is not null || proposal is null)
        {
            await state.ReleaseAsync(cancellationToken);
            return refused ?? StateId.Proposal.NotFound;
        }

        var now = timeProvider.GetUtcNow();
        if (entity is null)
        {
            entity = StateEntity.Create(campaignId, choice.Value.Kind, choice.Value.Name!, [], now);
            state.Add(entity);
        }

        // The note's own words for the entity become an alias, unless they already name another one.
        if (!entity.IsNamed(proposal.EntityName) && !await state.IsNameTakenAsync(campaignId, proposal.EntityName, cancellationToken))
        {
            entity.Edit(name: null, [.. entity.Aliases, proposal.EntityName], kind: null, now);
        }

        state.Add(StateFact.Accept(entity, proposal, now, factKey.Value, value.Value));
        proposal.Decide(StateProposalState.Accepted, now);
        if (!await state.SaveAsync(cancellationToken))
        {
            return StateErrors.NameConflict;
        }

        events.Changed(campaignId, proposal.SourceId);
        return await view.FindEntityAsync(campaignId, entity.Id, cancellationToken);
    }

    /// <summary>An existing entity's id, or the name and kind of a new one.</summary>
    private sealed record EntityChoice(Guid? ExistingId, string? Name, StateEntityKind Kind)
    {
        public static Result<EntityChoice> Parse(string? id, string? name, string? kind)
        {
            if (id is not null)
            {
                var existing = StateId.Entity.Parse(id);
                return existing.IsSuccess ? new EntityChoice(existing.Value, null, default) : existing.Error!.ForField("entity.id");
            }

            var newName = StateText.ParseName(name);
            var newKind = StateInput.Kind(kind);
            var invalid = StateInput.Combine(
                newName is null ? StateErrors.NameInvalid.ForField("entity.name") : null,
                newKind is { IsSuccess: true, Value: not null } ? null : StateErrors.KindInvalid.ForField("entity.kind"));
            return invalid is null ? new EntityChoice(null, newName, newKind.Value!.Value) : invalid;
        }
    }
}

/// <param name="Key">The GM's correction, or null to take the proposal's; likewise <paramref name="Value"/>.</param>
public sealed record AcceptStateProposalCommand(
    string CampaignId, string ProposalId, string? EntityId, string? EntityName, string? EntityKind, string? Key, string? Value)
    : IRequest<Result<StateEntityDto>>;
