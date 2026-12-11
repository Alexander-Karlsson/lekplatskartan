using Testcontainers.PostgreSql;

namespace Lekplatskartan.Api.Tests;

public sealed class PostgisFixture : IAsyncDisposable
{
    private PostgreSqlContainer? _container;

    public async Task<string> StartAsync(CancellationToken cancellationToken)
    {
        _container = new PostgreSqlBuilder("postgis/postgis:17-3.5").Build();
        await _container.StartAsync(cancellationToken);
        return _container.GetConnectionString();
    }

    public ValueTask DisposeAsync() => _container?.DisposeAsync() ?? ValueTask.CompletedTask;
}
