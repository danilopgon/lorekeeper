using Microsoft.Extensions.Options;

namespace Api.Modules.Sources.Infrastructure.Notion;

/// <summary>Spaces every Notion request of the installation by <c>1 / RequestsPerSecond</c>, across campaigns and runs.</summary>
public sealed class NotionRateGate(IOptions<NotionOptions> options, TimeProvider timeProvider)
{
    private readonly SemaphoreSlim _turn = new(1, 1);
    private DateTimeOffset _next = DateTimeOffset.MinValue;

    public async Task WaitAsync(CancellationToken cancellationToken)
    {
        await _turn.WaitAsync(cancellationToken);
        try
        {
            var now = timeProvider.GetUtcNow();
            if (_next > now)
            {
                await Task.Delay(_next - now, timeProvider, cancellationToken);
                now = _next;
            }

            _next = now + TimeSpan.FromSeconds(1 / options.Value.RequestsPerSecond);
        }
        finally
        {
            _turn.Release();
        }
    }
}
