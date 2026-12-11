using Lekplatskartan.Api.Deployment;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Lekplatskartan.Api.Data;

internal static class DatabaseMigration
{
    public static async Task<int> RunReleaseAsync(IServiceProvider services)
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("DatabaseMigration");
        if (!ProductionOptions.ValidDatabase(services.GetRequiredService<IConfiguration>().GetConnectionString("Default")))
        {
            logger.LogError("ConnectionStrings:Default must be an Npgsql connection string with Host, Database and Username.");
            return 1;
        }

        logger.LogInformation("Applying database migrations.");
        try
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
        }
        catch (PostgresException error)
        {
            logger.LogError("Database migrations failed with PostgreSQL SQLSTATE {SqlState}.", error.SqlState);
            return 1;
        }
        catch (Exception error)
        {
            logger.LogError("Database migrations failed with {ErrorType}.", error.GetType().Name);
            return 1;
        }
        logger.LogInformation("Database migrations completed.");
        return 0;
    }
}
