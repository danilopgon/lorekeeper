namespace Api.Modules.Sources.Domain;

/// <summary>A campaign's Notion root (`03`, NotionConnection); the root's own text is never a source.</summary>
public sealed class NotionConnection
{
    private NotionConnection()
    {
        RootPageId = null!;
        RootTitle = null!;
    }

    public Guid CampaignId { get; private set; }

    /// <summary>A lowercase dashed UUID.</summary>
    public string RootPageId { get; private set; }

    /// <summary>The root's title when it was last read, for display only.</summary>
    public string RootTitle { get; private set; }

    public DateTimeOffset ConfiguredAt { get; private set; }

    public static NotionConnection Create(Guid campaignId, string rootPageId, string rootTitle, DateTimeOffset now) => new()
    {
        CampaignId = campaignId,
        RootPageId = rootPageId,
        RootTitle = rootTitle,
        ConfiguredAt = now.ToUniversalTime()
    };

    public void Retitle(string rootTitle) => RootTitle = rootTitle;

    /// <summary>
    /// Points the campaign at another root. Its Notion sources stay until the sync this change starts (`03`); the same
    /// root is only retitled.
    /// </summary>
    public void ChangeRoot(string rootPageId, string rootTitle, DateTimeOffset now)
    {
        RootTitle = rootTitle;
        if (RootPageId != rootPageId)
        {
            RootPageId = rootPageId;
            ConfiguredAt = now.ToUniversalTime();
        }
    }
}
