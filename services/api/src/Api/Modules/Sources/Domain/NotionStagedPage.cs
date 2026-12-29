namespace Api.Modules.Sources.Domain;

/// <summary>
/// A page a sync run read, kept until the run has read the whole tree and applied it (`03`, NotionSyncRun). Its body is
/// already rendered; its properties wait for the end, when every related page's title is known.
/// </summary>
public sealed class NotionStagedPage
{
    private NotionStagedPage()
    {
        NotionPageId = null!;
        ContainerId = null!;
        ParentPageId = null!;
        NotionTitle = null!;
        Properties = null!;
        Unsupported = null!;
        Warnings = null!;
    }

    public Guid RunId { get; private set; }
    public Guid CampaignId { get; private set; }

    /// <summary>The order in which the run read it, breadth first.</summary>
    public int Ordinal { get; private set; }

    public string NotionPageId { get; private set; }
    public string ContainerId { get; private set; }
    public string ParentPageId { get; private set; }
    public string NotionTitle { get; private set; }

    /// <summary>The rendered blocks; null when they could not be read, so its source is kept as it is.</summary>
    public string? Body { get; private set; }

    /// <summary>The property values as JSON.</summary>
    public string Properties { get; private set; }

    /// <summary>Unsupported block counts by type, as a JSON object.</summary>
    public string Unsupported { get; private set; }

    /// <summary>The warning kinds found while reading, as a JSON array.</summary>
    public string Warnings { get; private set; }

    public static NotionStagedPage Create(
        Guid runId,
        Guid campaignId,
        int ordinal,
        string notionPageId,
        string containerId,
        string parentPageId,
        string notionTitle,
        string? body,
        string properties,
        string unsupported,
        string warnings) => new()
        {
            RunId = runId,
            CampaignId = campaignId,
            Ordinal = ordinal,
            NotionPageId = notionPageId,
            ContainerId = containerId,
            ParentPageId = parentPageId,
            NotionTitle = notionTitle,
            Body = body,
            Properties = properties,
            Unsupported = unsupported,
            Warnings = warnings
        };
}
