using System.Globalization;
using System.Text.Json;
using Api.Modules.State.Domain;

namespace Api.Modules.State.Application.Proposing;

/// <summary>The valid changes of a reply, in order, and how many items were dropped as invalid (`05`, Validation).</summary>
public sealed record ProposalReply(IReadOnlyList<ProposedChange> Changes, int Invalid)
{
    private static readonly HashSet<string> Placeholders = ["null", "nada", "ninguno", "desconocido", "n/a", "-"];

    /// <summary>
    /// Reads the JSON object from the first <c>{</c> to the last <c>}</c>, since some models wrap it in a code fence.
    /// Returns null when there is no such object or it has no list of proposals.
    /// </summary>
    /// <param name="fragments">The batch's fragments; <c>[F1]</c> is the first.</param>
    public static ProposalReply? Parse(string reply, IReadOnlyList<CitedFragment> fragments)
    {
        var start = reply.IndexOf('{', StringComparison.Ordinal);
        var end = reply.LastIndexOf('}');
        if (start < 0 || end < start)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(reply.AsMemory()[start..(end + 1)]);
            if (!document.RootElement.TryGetProperty("propuestas", out var items) || items.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var changes = items.EnumerateArray().Select(item => Change(item, fragments)).ToList();
            return new ProposalReply([.. changes.OfType<ProposedChange>()], changes.Count(change => change is null));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static ProposedChange? Change(JsonElement item, IReadOnlyList<CitedFragment> fragments)
    {
        if (item.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var name = StateText.ParseName(Text(item, "entidad"));
        var key = StateText.ParseKey(Text(item, "clave"));
        var value = StateText.ParseValue(Text(item, "valor"));
        var fragment = FragmentNumber(item);
        return name is not null && Kind(Text(item, "tipo")) is { } kind && key is not null && value is not null
            && !Placeholders.Contains(StateText.MatchForm(value))
            && fragment >= 1 && fragment <= fragments.Count
                ? new ProposedChange(name, kind, key, value, StateText.ParseName(Text(item, "coincide")), fragments[fragment - 1])
                : null;
    }

    private static StateEntityKind? Kind(string? kind) => kind?.Trim().ToLowerInvariant() switch
    {
        "npc" => StateEntityKind.Npc,
        "place" => StateEntityKind.Place,
        "faction" => StateEntityKind.Faction,
        "item" => StateEntityKind.Item,
        _ => null
    };

    /// <summary>The cited fragment as a JSON number or numeric string; 0 when missing or not a whole number.</summary>
    private static int FragmentNumber(JsonElement item) =>
        !item.TryGetProperty("fragmento", out var fragment) ? 0
        : fragment.ValueKind == JsonValueKind.Number && fragment.TryGetInt32(out var number) ? number
        : int.TryParse(Text(item, "fragmento"), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed
        : 0;

    private static string? Text(JsonElement item, string name)
    {
        if (!item.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        try
        {
            return value.GetString();
        }
        catch (InvalidOperationException)
        {
            // An escaped lone surrogate is valid JSON but not text.
            return null;
        }
    }
}
