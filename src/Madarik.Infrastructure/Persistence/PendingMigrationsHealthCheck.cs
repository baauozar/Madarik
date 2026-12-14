using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Madarik.Infrastructure.Persistence;

/// <summary>
/// /health/ready fails while there are migrations not yet applied: production does not apply them automatically, so a build deployed before
/// migrate.sql was run used to start up "healthy" and then throw SQL errors at the first write to a new column (the encrypted columns in particular).
/// After the first success the query is not repeated: migrations are not undone while the application runs.
/// </summary>
public sealed class PendingMigrationsHealthCheck(AppDbContext db) : IHealthCheck
{
    private static volatile bool _allApplied;

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (_allApplied || !db.Database.IsRelational())
            return HealthCheckResult.Healthy();

        var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
        if (pending.Count == 0)
        {
            _allApplied = true;
            return HealthCheckResult.Healthy();
        }

        return HealthCheckResult.Unhealthy(
            $"{pending.Count} migration(s) not applied: {string.Join(", ", pending.Take(5))}. Run migrate.sql before serving traffic.");
    }
}
