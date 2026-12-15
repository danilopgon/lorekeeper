using Api.SharedKernel;

namespace Api.Modules.State.Domain;

/// <summary>The ids of State routes: each kind has its own codes for a malformed id and for one its campaign does not have (`06`).</summary>
public sealed record StateId(Error Invalid, Error NotFound)
{
    public static StateId Entity { get; } = Of("entity");
    public static StateId Fact { get; } = Of("fact");
    public static StateId Proposal { get; } = Of("proposal");

    public Result<Guid> Parse(string? value) => CanonicalUuid.TryParse(value, out var id) ? id : Invalid;

    private static StateId Of(string kind) => new(
        Error.Validation($"state_{kind}_id_invalid", $"State {kind} id is invalid."),
        Error.NotFound($"state_{kind}_not_found", $"State {kind} was not found."));
}

public static class StateErrors
{
    public static Error NameInvalid { get; } =
        Error.Validation("state_entity_name_invalid", $"Send a name of 1 to {StateText.MaxNameLength} characters.").ForField("name");

    public static Error AliasInvalid { get; } =
        Error.Validation("state_entity_alias_invalid", $"Send aliases of 1 to {StateText.MaxNameLength} characters.").ForField("aliases");

    public static Error KindInvalid { get; } =
        Error.Validation("state_entity_kind_invalid", "Send a kind: npc, place, faction or item.").ForField("kind");

    public static Error KeyInvalid { get; } =
        Error.Validation("state_fact_key_invalid", $"Send a key of 1 to {StateText.MaxKeyLength} characters.").ForField("key");

    public static Error ValueInvalid { get; } =
        Error.Validation("state_fact_value_invalid", $"Send a value of 1 to {StateText.MaxValueLength} characters.").ForField("value");

    public static Error NameConflict { get; } =
        Error.Conflict("state_entity_name_conflict", "Another entity of the campaign already has that name or alias.");

    public static Error FactNotFlagged { get; } = Error.Conflict("state_fact_not_flagged", "The fact needs no review.");

    public static Error FactNotUpdated { get; } = Error.Conflict("state_fact_not_updated", "The fact's source has no new version to cite.");

    public static Error SourceTooLarge { get; } =
        Error.Conflict("state_source_too_large", "The source is too large for the AI to read; split it into smaller ones.");

    public static Error ProposalDecided { get; } = Error.Conflict("state_proposal_decided", "The proposal was already accepted or rejected.");

    public static Error ProposalStale { get; } = Error.Conflict("state_proposal_stale", "The proposal's source has changed since it was read.");
}
