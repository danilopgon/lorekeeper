using Api.Modules.State.Domain;
using Api.SharedKernel;

namespace Api.Modules.State.Application;

/// <summary>Parses what the GM sends; an absent field is null and stays as it is (`06`).</summary>
public static class StateInput
{
    public static Result<string?> Name(string? value) => Optional(value, StateText.ParseName, StateErrors.NameInvalid);

    public static Result<string?> Key(string? value) => Optional(value, StateText.ParseKey, StateErrors.KeyInvalid);

    public static Result<string?> Value(string? value) => Optional(value, StateText.ParseValue, StateErrors.ValueInvalid);

    public static Result<IReadOnlyList<string>?> Aliases(IReadOnlyList<string?>? values)
    {
        var parsed = values?.Select(StateText.ParseName).ToList();
        return parsed?.Contains(null) == true ? StateErrors.AliasInvalid : Result<IReadOnlyList<string>?>.Success(parsed?.OfType<string>().ToList());
    }

    public static Result<StateEntityKind?> Kind(string? value)
    {
        var parsed = StateText.ParseKind(value);
        return value is null || parsed is not null ? Result<StateEntityKind?>.Success(parsed) : StateErrors.KindInvalid;
    }

    /// <summary>Every failed field as one error, or null when all are valid.</summary>
    public static Error? Combine(params Error?[] errors)
    {
        var fields = errors.OfType<Error>().SelectMany(error => error.Fields).ToList();
        return fields.Count == 0 ? null : Error.InvalidFields(errors.OfType<Error>().First().Message, fields);
    }

    private static Result<string?> Optional(string? value, Func<string?, string?> parse, Error invalid)
    {
        if (value is null)
        {
            return Result<string?>.Success(null);
        }

        return parse(value) is { } parsed ? parsed : invalid;
    }
}
