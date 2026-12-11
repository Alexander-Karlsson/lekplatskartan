using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Lekplatskartan.Api.Data;

internal sealed class DatabaseHealthCheck(AppDbContext db, IHostEnvironment environment) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (!await db.Database.CanConnectAsync(cancellationToken))
        {
            return HealthCheckResult.Unhealthy("PostgreSQL is unavailable.");
        }
        if (environment.IsProduction())
        {
            // A new release must be able to read its key ring before it serves traffic.
            _ = await db.DataProtectionKeys.AnyAsync(cancellationToken);
        }
        return HealthCheckResult.Healthy();
    }
}
