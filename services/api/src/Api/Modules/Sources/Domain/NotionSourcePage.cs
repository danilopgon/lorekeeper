namespace Api.Modules.Sources.Domain;

/// <summary>Links a Notion page to the source a sync made of it, one per campaign and page (`03`, NotionPage).</summary>
public sealed class NotionSourcePage
{
    private NotionSourcePage()
    {
        NotionPageId = null!;
        ContainerId = null!;
        ParentPageId = null!;
        NotionTitle = null!;
    }

    public Guid CampaignId { get; private set; }

    /// <summary>A lowercase dashed UUID; only meaningful together with <see cref="CampaignId"/>.</summary>
    public string NotionPageId { get; private set; }

    public Guid SourceId { get; private set; }

    /// <summary>The page or database whose listing contained the page at the last run that read it.</summary>
    public string ContainerId { get; private set; }

    /// <summary>The page whose blocks held the page or its database at that run; a row's container is its database.</summary>
    public string ParentPageId { get; private set; }

    /// <summary>The page's Notion title at the last run that read it; relations fall back to it.</summary>
    public string NotionTitle { get; private set; }

    public bool TitleEdited { get; private set; }
    public bool KnowledgeStatusEdited { get; private set; }
    public bool SessionNumberEdited { get; private set; }

    /// <summary>Set when the operator removed the source; the page is not imported again while it stays under the root.</summary>
    public DateTimeOffset? ExcludedAt { get; private set; }

    public bool IsExcluded => ExcludedAt is not null;

    public static NotionSourcePage Create(
        Guid campaignId,
        string notionPageId,
        Guid sourceId,
        string containerId,
        string parentPageId,
        string notionTitle) => new()
        {
            CampaignId = campaignId,
            NotionPageId = notionPageId,
            SourceId = sourceId,
            ContainerId = containerId,
            ParentPageId = parentPageId,
            NotionTitle = notionTitle
        };

    /// <summary>Records where a run found the page and its title then.</summary>
    public void Read(string containerId, string parentPageId, string notionTitle)
    {
        ContainerId = containerId;
        ParentPageId = parentPageId;
        NotionTitle = notionTitle;
    }
}
