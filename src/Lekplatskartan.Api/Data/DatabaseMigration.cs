using Lekplatskartan.Api.Deployment;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Lekplatskartan.Api.Data;

internal static class DatabaseMigration
{
    public static async Task<int> RunReleaseAsync(IServiceProvider services)
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("DatabaseMigration");
        var config = services.GetRequiredService<IConfiguration>();
        var setting = DatabaseConnection.Setting(config, migrateOnly: true);
        if (setting != DatabaseConnection.DirectUrl)
        {
            logger.LogWarning("DATABASE_URL_DIRECT is required for the production release configuration and is missing. Falling back to {DatabaseSetting}.", setting);
        }
        var connection = DatabaseConnection.Read(config, migrateOnly: true);
        if (connection is null)
        {
            logger.LogError("{DatabaseConfigurationError}", DatabaseConnection.ValidationMessage(setting));
            return 1;
        }

        logger.LogInformation("Applying database migrations.");
        try
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(connection, postgres => postgres.UseNetTopologySuite()).Options;
            await using var db = new AppDbContext(options);
            await db.Database.MigrateAsync();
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
