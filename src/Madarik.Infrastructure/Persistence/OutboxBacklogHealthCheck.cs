using Madarik.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Madarik.Infrastructure.Persistence;

/// <summary>
/// /health/ready returns Degraded (not Unhealthy: the site is serving, only email is late) when outbox messages are delayed
/// by more than 15 minutes or dead messages exist. A stalled sender used to be visible only to someone who opened the outbox page in the admin dashboard.
/// The oldest pending Normal message is reported on its own: High mail goes first, so Normal mail waiting while High mail
/// flows (starvation) shows up as "Normal mail late" even when the High queue looks healthy.
/// </summary>
public sealed class OutboxBacklogHealthCheck(AppDbContext db, TimeProvider clock) : IHealthCheck
{
    public static readonly TimeSpan MaxPendingAge = TimeSpan.FromMinutes(15);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var cutoff = now - MaxPendingAge;
        var pending = db.OutboxMessages.AsNoTracking().Where(m => m.ProcessedOnUtc == null && !m.IsDeadLetter);
        var stale = await pending.CountAsync(m => m.OccurredOnUtc < cutoff, cancellationToken);
        var dead = await db.OutboxMessages.AsNoTracking()
            .CountAsync(m => m.IsDeadLetter, cancellationToken);
        var oldestNormal = await pending.Where(m => m.Priority == OutboxPriority.Normal)
            .MinAsync(m => (DateTime?)m.OccurredOnUtc, cancellationToken);
        var normalWaitMinutes = oldestNormal is { } at ? (int)Math.Max(0, (now - at).TotalMinutes) : 0;
        var normalLate = oldestNormal is { } oldest && oldest < cutoff;

        var data = new Dictionary<string, object>
        {
            ["stalePending"] = stale,
            ["deadLetters"] = dead,
            ["oldestNormalPendingMinutes"] = normalWaitMinutes
        };
        if (stale == 0 && dead == 0 && !normalLate)
            return HealthCheckResult.Healthy(data: data);

        var description = $"Outbox: {stale} message(s) pending over {MaxPendingAge.TotalMinutes:0} minutes, {dead} dead letter(s).";
        if (normalLate)
            description += $" Normal mail late: the oldest has waited {normalWaitMinutes} minutes.";
        return HealthCheckResult.Degraded(description, data: data);
    }
}
