using Api.SharedKernel;

namespace Api.Modules.Sources.Application.Notion;

/// <summary>Failures of the Notion routes (`06`, Notion).</summary>
public static class NotionConnectionErrors
{
    public static readonly Error SyncInProgress =
        Error.Conflict("notion_sync_in_progress", "A Notion sync of this campaign is already queued or running.");

    public static readonly Error RootChangeUnconfirmed =
        Error.Conflict("notion_root_change_unconfirmed", "Changing the root needs confirmation: the campaign has Notion sources.");

    public static readonly Error RootNotConfigured =
        Error.Conflict("notion_root_not_configured", "The campaign has no Notion root.");

    public static readonly Error ExclusionNotFound =
        Error.NotFound("notion_exclusion_not_found", "The campaign has no excluded Notion page with this id.");
}
