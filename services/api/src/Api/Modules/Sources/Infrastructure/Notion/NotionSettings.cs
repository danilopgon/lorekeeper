using Api.Modules.Sources.Application.Notion;
using Microsoft.Extensions.Options;

namespace Api.Modules.Sources.Infrastructure.Notion;

public sealed class NotionSettings(IOptions<NotionOptions> options) : INotionSettings
{
    public bool IsConfigured => options.Value.IsConfigured;
}
