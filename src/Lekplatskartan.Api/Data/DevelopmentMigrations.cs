using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Lekplatskartan.Api.Data;

internal sealed class DevelopmentMigrations(
    IServiceScopeFactory scopes, ILogger<DevelopmentMigrations> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            try
            {
                await db.Database.MigrateAsync(stoppingToken);
                return;
            }
            catch (NpgsqlException exception) when (exception.IsTransient)
            {
                logger.LogWarning("PostgreSQL is unavailable. Retrying development migrations in five seconds.");
            }

            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
    }
}
