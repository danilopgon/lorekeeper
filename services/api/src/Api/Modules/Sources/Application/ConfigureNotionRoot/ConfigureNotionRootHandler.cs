using Api.Modules.Sources.Application.Notion;
using Api.Modules.Sources.Application.SourceEvents;
using Api.Modules.Sources.Domain;
using Api.SharedKernel;
using FluentValidation;
using MediatR;

namespace Api.Modules.Sources.Application.ConfigureNotionRoot;

/// <summary>
/// Reads the root from Notion, saves it and queues a sync (`06`, <c>PUT /notion/root</c>). Notion is read before the
/// transaction that saves the root and queues the run, so no transaction stays open across a Notion request.
/// </summary>
public sealed class ConfigureNotionRootHandler(
    SourceLookup lookup,
    INotionSettings settings,
    IValidator<ConfigureNotionRootCommand> validator,
    INotionRepository notion,
    INotionReader reader,
    INotionQueries queries,
    INotionSyncEvents events,
    TimeProvider timeProvider) : IRequestHandler<ConfigureNotionRootCommand, Result<NotionDto>>
{
    public async Task<Result<NotionDto>> Handle(ConfigureNotionRootCommand command, CancellationToken cancellationToken)
    {
        var campaignId = await lookup.FindCampaignAsync(command.CampaignId, cancellationToken);
        if (!campaignId.IsSuccess)
        {
            return campaignId.Error!;
        }

        if (!settings.IsConfigured)
        {
            return NotionErrors.NotConfigured;
        }

        if (await validator.ShapeErrorAsync(command, cancellationToken) is { } shapeError)
        {
            return shapeError;
        }

        var rootPageId = NotionPageIdParser.ParseLink(command.Page);
        if (!rootPageId.IsSuccess)
        {
            return rootPageId.Error!;
        }

        if (await notion.HasActiveRunAsync(campaignId.Value, cancellationToken))
        {
            return NotionConnectionErrors.SyncInProgress;
        }

        var connection = await notion.FindConnectionAsync(campaignId.Value, cancellationToken);
        if (connection is not null && connection.RootPageId != rootPageId.Value && command.Confirm != true
            && await notion.HasNotionSourcesAsync(campaignId.Value, cancellationToken))
        {
            return NotionConnectionErrors.RootChangeUnconfirmed;
        }

        var root = await reader.GetPageAsync(rootPageId.Value, cancellationToken);
        if (!root.IsSuccess)
        {
            return RootError(NotionSyncErrors.ForRoot(root.Error!));
        }

        if (root.Value.InTrash)
        {
            return NotionSyncErrors.RootNotAccessible;
        }

        var seenRootPageId = connection?.RootPageId;
        var now = timeProvider.GetUtcNow();
        if (connection is null)
        {
            notion.AddConnection(NotionConnection.Create(campaignId.Value, rootPageId.Value, root.Value.Title, now));
        }
        else
        {
            connection.ChangeRoot(rootPageId.Value, root.Value.Title, now);
        }

        if (!await notion.QueueRunAsync(NotionSyncRun.Create(campaignId.Value, rootPageId.Value, now), seenRootPageId, cancellationToken))
        {
            return NotionConnectionErrors.SyncInProgress;
        }

        events.Changed(campaignId.Value);
        return NotionDto.From(settings.IsConfigured, await queries.GetAsync(campaignId.Value, cancellationToken));
    }

    /// <summary>The public errors of reading the root (`06`); anything unexpected is <c>notion_sync_failed</c>.</summary>
    private static Error RootError(Error error) =>
        error == NotionSyncErrors.RootNotAccessible || error == NotionErrors.NotAPage
            || error == NotionErrors.Unauthorized || error == NotionErrors.Unavailable
            ? error
            : NotionErrors.Failed;
}

/// <param name="Page">A Notion link or page id.</param>
/// <param name="Confirm">True to change the root of a campaign that has Notion sources.</param>
public sealed record ConfigureNotionRootCommand(string CampaignId, string? Page, bool? Confirm) : IRequest<Result<NotionDto>>;

/// <summary>Request shape only (ADR-011): whether the text holds a page id is read by <see cref="NotionPageIdParser"/>.</summary>
public sealed class ConfigureNotionRootValidator : AbstractValidator<ConfigureNotionRootCommand>
{
    public const int MaxPageLength = 2000;

    public ConfigureNotionRootValidator()
    {
        RuleFor(command => command.Page)
            .MaximumLength(MaxPageLength)
            .WithErrorCode(NotionPageIdParser.RootInvalidCode)
            .WithMessage($"A Notion link or page id has at most {MaxPageLength} characters.");
    }
}
