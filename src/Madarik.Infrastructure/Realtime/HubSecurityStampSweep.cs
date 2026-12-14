using Madarik.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Madarik.Infrastructure.Realtime;

/// <summary>
/// Every two minutes: each open hub connection's security stamp (from the cookie it connected with) is compared with the
/// account's current stamp, and a connection whose stamp no longer matches is aborted. Page requests already get this
/// check from the cookie validation interval; a WebSocket is never re-validated by the cookie handler, so without this a
/// session cutoff that never reached this server (issued while Redis was down by a server that then restarted) would
/// leave the connection open until it closed by itself. A lock, role removal, deletion, password change or 2FA reset all
/// rotate the stamp. A connection whose cookie carries no stamp claim is left to the cutoffs.
/// </summary>
public sealed class HubSecurityStampSweep(
    HubSessionRegistry hubs,
    IServiceScopeFactory scopeFactory,
    IOptions<IdentityOptions> identityOptions,
    TimeProvider clock,
    ILogger<HubSecurityStampSweep> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(2);
    private const int BatchSize = 500;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Interval, clock, stoppingToken);
                await SweepAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // The database may be briefly unreachable: the next pass tries again.
                logger.LogWarning(ex, "Hub security stamp sweep failed; it runs again in {Interval}.", Interval);
            }
        }
    }

    /// <returns>How many connections were aborted.</returns>
    public async Task<int> SweepAsync(CancellationToken ct)
    {
        var stampClaim = identityOptions.Value.ClaimsIdentity.SecurityStampClaimType;
        var open = hubs.Snapshot()
            .Select(e => (e.UserId, e.Connection, Stamp: e.Connection.User?.FindFirst(stampClaim)?.Value))
            .Where(e => !string.IsNullOrEmpty(e.Stamp))
            .ToList();
        if (open.Count == 0)
            return 0;

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var current = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var chunk in open.Select(e => e.UserId).Distinct(StringComparer.OrdinalIgnoreCase).Chunk(BatchSize))
        {
            var rows = await db.Users.AsNoTracking()
                .Where(u => chunk.Contains(u.Id))
                .Select(u => new { u.Id, u.SecurityStamp })
                .ToListAsync(ct);
            foreach (var row in rows)
                current[row.Id] = row.SecurityStamp;
        }

        // An account that is gone, or whose stamp changed, ends its connections.
        var stale = open
            .Where(e => !current.TryGetValue(e.UserId, out var stamp) || !string.Equals(stamp, e.Stamp, StringComparison.Ordinal))
            .Select(e => e.Connection)
            .ToList();
        return stale.Count == 0 ? 0 : hubs.Abort(stale);
    }
}
