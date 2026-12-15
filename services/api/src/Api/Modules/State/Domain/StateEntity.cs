namespace Api.Modules.State.Domain;

public enum StateEntityKind
{
    Npc,
    Place,
    Faction,
    Item
}

/// <summary>Something of the campaign the GM keeps facts about (`03`, StateEntity).</summary>
public sealed class StateEntity
{
    private readonly List<StateEntityName> _names = [];

    private StateEntity()
    {
        Name = null!;
        Aliases = [];
    }

    private StateEntity(Guid campaignId, StateEntityKind kind, string name, string[] aliases, DateTimeOffset now)
    {
        Id = Guid.NewGuid();
        CampaignId = campaignId;
        Kind = kind;
        Name = name;
        Aliases = aliases;
        CreatedAt = now;
        UpdatedAt = now;
        _names.AddRange(aliases.Prepend(name)
            .Select(StateText.MatchForm)
            .Distinct(StringComparer.Ordinal)
            .Select(form => new StateEntityName(campaignId, form, Id)));
    }

    public Guid Id { get; private set; }
    public Guid CampaignId { get; private set; }
    public StateEntityKind Kind { get; private set; }
    public string Name { get; private set; }
    public string[] Aliases { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>The match forms of its name and aliases, which no other entity of the campaign may share.</summary>
    public IReadOnlyList<StateEntityName> Names => _names;

    /// <param name="name">Already parsed with <see cref="StateText.ParseName"/>, as are the aliases.</param>
    public static StateEntity Create(Guid campaignId, StateEntityKind kind, string name, IEnumerable<string> aliases, DateTimeOffset now) =>
        new(campaignId, kind, name, [.. aliases], now.ToUniversalTime());
}

/// <summary>One match form an entity answers to; its key is what keeps names unique in a campaign.</summary>
public sealed record StateEntityName(Guid CampaignId, string MatchForm, Guid EntityId);
