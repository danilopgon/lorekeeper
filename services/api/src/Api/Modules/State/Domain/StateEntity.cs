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
        IndexNames();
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
        new(campaignId, kind, name, WithoutRepeats(name, aliases), now.ToUniversalTime());

    /// <summary>Changes what is given; an alias that repeats the name or another alias is dropped. Needs <see cref="Names"/> loaded.</summary>
    public void Edit(string? name, IReadOnlyList<string>? aliases, StateEntityKind? kind, DateTimeOffset now)
    {
        var (editedKind, editedName) = (kind ?? Kind, name ?? Name);
        var editedAliases = WithoutRepeats(editedName, aliases ?? Aliases);
        if (editedKind == Kind && editedName == Name && editedAliases.SequenceEqual(Aliases, StringComparer.Ordinal))
        {
            return;
        }

        (Kind, Name, Aliases) = (editedKind, editedName, editedAliases);
        UpdatedAt = now.ToUniversalTime();
        IndexNames();
    }

    public bool IsNamed(string name) => _names.Exists(known => known.MatchForm == StateText.MatchForm(name));

    private static string[] WithoutRepeats(string name, IEnumerable<string> aliases) =>
        [.. aliases.Prepend(name).DistinctBy(StateText.MatchForm, StringComparer.Ordinal).Skip(1)];

    /// <summary>Keeps the rows of unchanged forms, because a row's key cannot be deleted and added in one save.</summary>
    private void IndexNames()
    {
        var forms = Aliases.Prepend(Name).Select(StateText.MatchForm).ToHashSet(StringComparer.Ordinal);
        _names.RemoveAll(known => !forms.Contains(known.MatchForm));
        forms.ExceptWith(_names.Select(known => known.MatchForm));
        _names.AddRange(forms.Select(form => new StateEntityName(CampaignId, form, Id)));
    }
}

/// <summary>One match form an entity answers to; its key is what keeps names unique in a campaign.</summary>
public sealed record StateEntityName(Guid CampaignId, string MatchForm, Guid EntityId);
