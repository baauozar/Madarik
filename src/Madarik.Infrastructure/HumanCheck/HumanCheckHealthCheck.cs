using System.Globalization;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Madarik.Infrastructure.HumanCheck;

/// <summary>
/// /health/ready is Degraded (the site still serves) while the human check cannot verify: Cloudflare unreachable, so
/// checked forms go through unchecked under OnOutage=Allow (or are refused under Refuse), or the secret key refused, so
/// every checked form is refused. Healthy again after the next ordinary answer. Healthy when the check is off.
/// </summary>
public sealed class HumanCheckHealthCheck(HumanCheckHealth health, IOptions<TurnstileOptions> options) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (!options.Value.IsOn)
            return Task.FromResult(HealthCheckResult.Healthy("Human check is off."));

        var (state, since) = health.Current;
        var at = since?.ToString("u", CultureInfo.InvariantCulture) ?? "unknown";
        return Task.FromResult(state switch
        {
            HumanCheckHealthState.Unreachable => HealthCheckResult.Degraded(
                $"Cloudflare Turnstile verification unreachable since {at}; checked forms follow Security:Turnstile:OnOutage ({options.Value.OnOutage})."),
            HumanCheckHealthState.SecretRefused => HealthCheckResult.Degraded(
                $"Cloudflare refused Security:Turnstile:SecretKey since {at}; every checked form is refused until it is fixed."),
            _ => HealthCheckResult.Healthy()
        });
    }
}
