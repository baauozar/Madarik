using Madarik.Application.Common.Interfaces;
using Madarik.Infrastructure.HumanCheck;
using Microsoft.Extensions.Options;

namespace Madarik.WebUI.Services;

/// <summary>
/// Checks a posted form's human-check token and applies the outage policy, for the
/// <see cref="Filters.RequireHumanCheckAttribute"/> filter and the sign-in post. The answer is final: <see cref="HumanCheckOutcome.Passed"/>
/// also for an outage let through under <c>OnOutage=Allow</c>, which is logged and written to the activity log at most
/// once per <see cref="OutageActivityEvery"/>; <see cref="HumanCheckOutcome.Unavailable"/> only under <c>Refuse</c>.
/// A missing token or a refusal is refused in both modes. When the check is off every post passes.
/// </summary>
public sealed class HumanCheckGate(
    IHumanCheckVerifier verifier,
    IOptions<TurnstileOptions> options,
    IRequestThrottle throttle,
    IActivityLogger activity,
    ILogger<HumanCheckGate> logger)
{
    /// <summary>The form field the widget fills (Cloudflare's default name).</summary>
    public const string TokenField = "cf-turnstile-response";

    public const string OutageActivity = "HumanCheck.Unavailable";
    public static readonly TimeSpan OutageActivityEvery = TimeSpan.FromMinutes(5);
    private const string OutageActivitySeat = "human-check-unavailable-activity";

    public bool IsEnabled => options.Value.IsOn;

    public async Task<HumanCheckOutcome> CheckAsync(HttpContext http, string action, CancellationToken ct)
    {
        if (!IsEnabled)
            return HumanCheckOutcome.Passed;

        var outcome = await verifier.VerifyAsync(await TokenFromAsync(http.Request, ct), action, ct);
        if (outcome != HumanCheckOutcome.Unavailable)
            return outcome;

        if (options.Value.OnOutage == HumanCheckOutagePolicy.Refuse)
        {
            logger.LogWarning("Human check unavailable on {Action}; the post is refused (Security:Turnstile:OnOutage=Refuse).", action);
            return HumanCheckOutcome.Unavailable;
        }

        logger.LogWarning("Human check unavailable on {Action}; the post goes on unchecked (Security:Turnstile:OnOutage=Allow).", action);
        await RecordOutageAsync(action, ct);
        return HumanCheckOutcome.Passed;
    }

    /// <summary>The one token the form carries; none, or more than one, reads as no token.</summary>
    private static async Task<string?> TokenFromAsync(HttpRequest request, CancellationToken ct)
    {
        if (!request.HasFormContentType)
            return null;
        var form = await request.ReadFormAsync(ct);
        return form.TryGetValue(TokenField, out var values) && values.Count == 1 ? values[0] : null;
    }

    /// <summary>
    /// One activity row per outage window: a throttle seat keeps an outage from flooding the activity log. The seat is
    /// taken fail-closed (<see cref="IRequestThrottle.TryLockAsync"/>): while the throttle store is down too, no row is
    /// written rather than one per post; the warning log and the Degraded health check still show the outage.
    /// </summary>
    private async Task RecordOutageAsync(string action, CancellationToken ct)
    {
        if (!(await throttle.TryLockAsync(OutageActivitySeat, OutageActivityEvery, ct)).Acquired)
            return;

        try
        {
            await activity.LogAsync(OutageActivity, "HumanCheck", action,
                "Cloudflare Turnstile could not be reached; checked forms are accepted without the check (Security:Turnstile:OnOutage=Allow).",
                ct, actorUserId: "system", actorEmail: "system");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The post itself goes on: the warning above is already logged.
            logger.LogWarning(ex, "Could not write the {Activity} activity row.", OutageActivity);
        }
    }
}
