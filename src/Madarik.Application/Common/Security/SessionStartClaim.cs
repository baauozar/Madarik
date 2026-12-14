using System.Globalization;
using System.Security.Claims;
using Madarik.Application.Common.Interfaces;

namespace Madarik.Application.Common.Security;

/// <summary>
/// The time a session started, kept in the sign-in cookie. Stamped once when the cookie is first issued and copied
/// when the security stamp check rebuilds the principal, so it changes only with a real new sign-in. A session ends
/// when it started before the user's cutoff (<see cref="IActiveUserSessionTracker.GetCutoff"/>).
/// </summary>
public static class SessionStartClaim
{
    public const string Type = "madarik:sst";

    public static void StampIfMissing(ClaimsPrincipal? principal, DateTimeOffset nowUtc)
    {
        if (principal is null || principal.HasClaim(c => c.Type == Type))
            return;

        var identity = principal.Identities.FirstOrDefault(i => i.IsAuthenticated) ?? principal.Identity as ClaimsIdentity;
        identity?.AddClaim(new Claim(Type, nowUtc.UtcTicks.ToString(CultureInfo.InvariantCulture)));
    }

    public static void Remove(ClaimsPrincipal principal)
    {
        foreach (var identity in principal.Identities)
            foreach (var claim in identity.FindAll(Type).ToList())
                identity.TryRemoveClaim(claim);
    }

    /// <summary>Copies the start time to a rebuilt principal. A cookie that never had one keeps having none.</summary>
    public static void CopyTo(ClaimsPrincipal? from, ClaimsPrincipal? to)
    {
        var claim = from?.FindFirst(Type);
        if (claim is null || to is null || to.HasClaim(c => c.Type == Type))
            return;

        var identity = to.Identities.FirstOrDefault(i => i.IsAuthenticated) ?? to.Identity as ClaimsIdentity;
        identity?.AddClaim(new Claim(Type, claim.Value));
    }

    public static DateTimeOffset? Read(ClaimsPrincipal? principal)
    {
        var value = principal?.FindFirst(Type)?.Value;
        return long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) &&
               ticks >= DateTime.MinValue.Ticks && ticks <= DateTime.MaxValue.Ticks
            ? new DateTimeOffset(ticks, TimeSpan.Zero)
            : null;
    }

    /// <summary>The cutoff that ends this session, or null while it may continue.</summary>
    /// <param name="ignoringKeep">
    /// True for an open hub connection: the kept session gets no exemption (<see cref="SessionCutoff.EndsIgnoringKeep"/>).
    /// </param>
    public static SessionCutoff? EndedBy(string? userId, ClaimsPrincipal? principal, IActiveUserSessionTracker sessions, bool ignoringKeep = false)
    {
        if (string.IsNullOrWhiteSpace(userId) || sessions.GetCutoff(userId) is not { } cutoff)
            return null;

        var start = Read(principal);
        return (ignoringKeep ? cutoff.EndsIgnoringKeep(start) : cutoff.Ends(start)) ? cutoff : null;
    }
}
