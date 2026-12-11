using Npgsql;
using Testcontainers.PostgreSql;

namespace Lekplatskartan.Api.Tests;

public sealed class PostgisFixture : IAsyncDisposable
{
    internal const string ExternalVariable = "LEKPLATSKARTAN_TEST_POSTGRES";
    private PostgreSqlContainer? _container;
    private string? _adminConnection;
    private string? _database;
    private string? _connectionString;

    public async Task<string> StartAsync(CancellationToken cancellationToken)
    {
        if (_connectionString is not null)
        {
            return _connectionString;
        }
        if (Environment.GetEnvironmentVariable(ExternalVariable) is { Length: > 0 } external)
        {
            _adminConnection = external;
            var database = $"lekplatskartan_test_{Guid.NewGuid():N}";
            await using var connection = new NpgsqlConnection(external);
            await connection.OpenAsync(cancellationToken);
            await using var create = new NpgsqlCommand($"""CREATE DATABASE "{database}" """, connection);
            await create.ExecuteNonQueryAsync(cancellationToken);
            _database = database;
            _connectionString = new NpgsqlConnectionStringBuilder(external) { Database = database }.ConnectionString;
        }
        else
        {
            _container = new PostgreSqlBuilder("postgis/postgis:17-3.5").Build();
            await _container.StartAsync(cancellationToken);
            _connectionString = _container.GetConnectionString();
        }

        return _connectionString;
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
        if (_database is { } database)
        {
            using var pool = new NpgsqlConnection(_connectionString);
            NpgsqlConnection.ClearPool(pool);
            await using var connection = new NpgsqlConnection(_adminConnection);
            await connection.OpenAsync();
            await using var drop = new NpgsqlCommand($"""DROP DATABASE "{database}" WITH (FORCE)""", connection);
            await drop.ExecuteNonQueryAsync();
        }
    }
}
