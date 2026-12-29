using Api.Modules.Sources.Application.Notion;
using Api.SharedKernel;

namespace Integration.Modules.Sources.Notion;

/// <summary>A workspace each test describes, with a hook to look at the database while a run reads.</summary>
internal sealed class FakeNotionReader : INotionReader
{
    public Dictionary<string, Result<NotionPage>> Pages { get; } = [];

    public Dictionary<string, IReadOnlyList<NotionBlock>> Blocks { get; } = [];

    public Dictionary<string, IReadOnlyList<string>> DataSources { get; } = [];

    public Dictionary<string, IReadOnlyList<NotionPage>> Rows { get; } = [];

    public Dictionary<string, Error> BlockErrors { get; } = [];

    public Func<string, Task> BeforeBlocks { get; set; } = _ => Task.CompletedTask;

    public Func<string, Task> BeforePage { get; set; } = _ => Task.CompletedTask;

    public async Task<Result<NotionPage>> GetPageAsync(string pageId, CancellationToken cancellationToken)
    {
        await BeforePage(pageId);
        return Pages.TryGetValue(pageId, out var page) ? page : NotionErrors.NotAccessible;
    }

    public async Task<Result<IReadOnlyList<NotionBlock>>> GetBlocksAsync(string pageId, CancellationToken cancellationToken)
    {
        await BeforeBlocks(pageId);
        if (BlockErrors.TryGetValue(pageId, out var error))
        {
            return error;
        }

        return Result<IReadOnlyList<NotionBlock>>.Success(Blocks.TryGetValue(pageId, out var blocks) ? blocks : []);
    }

    public Task<Result<IReadOnlyList<string>>> GetDataSourcesAsync(string databaseId, CancellationToken cancellationToken) =>
        Task.FromResult(DataSources.TryGetValue(databaseId, out var sources)
            ? Result<IReadOnlyList<string>>.Success(sources)
            : NotionErrors.NotAccessible);

    public Task<Result<IReadOnlyList<NotionPage>>> QueryDataSourceAsync(string dataSourceId, CancellationToken cancellationToken) =>
        Task.FromResult(Rows.TryGetValue(dataSourceId, out var rows)
            ? Result<IReadOnlyList<NotionPage>>.Success(rows)
            : NotionErrors.NotAccessible);
}
