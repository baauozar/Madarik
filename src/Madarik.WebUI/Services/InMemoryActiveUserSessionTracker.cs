using System.Collections.Concurrent;
using System.Security.Claims;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Domain.Constants;
using Madarik.Infrastructure.Security;
using Madarik.WebUI.Helpers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Madarik.WebUI.Services;

/// <summary>
/// One server: the session radar and the session cutoffs live in this process (registered as a singleton, with the
/// singleton <see cref="SessionCutoffStore"/>, whose changes abort the hub connections).
/// </summary>
public sealed class InMemoryActiveUserSessionTracker(TimeProvider clock, SessionCutoffStore cutoffs) : IActiveUserSessionTracker
{
    private readonly ConcurrentDictionary<string, ActiveUserSessionDto> _sessions = new(StringComparer.OrdinalIgnoreCase);

    public void RecordActivity(
        string userId,
        string userEmail,
        string roleBadge,
        string ipAddress,
        string path,
        string userAgent)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return;

        if (_sessions.Count > 2000)
        {
            var cutoff = clock.GetUtcNow().UtcDateTime.AddMinutes(-60);
            foreach (var oldKey in _sessions.Where(kv => kv.Value.LastActivityUtc < cutoff).Select(kv => kv.Key).ToList())
            {
                _sessions.TryRemove(oldKey, out _);
            }
        }

        var shortUa = UserAgentSummary.Describe(userAgent);

        _sessions[userId] = new ActiveUserSessionDto(
            userId,
            userEmail,
            roleBadge,
            ipAddress,
            path,
            shortUa,
            clock.GetUtcNow().UtcDateTime);
    }

    public IReadOnlyList<ActiveUserSessionDto> GetActiveSessions(int withinMinutes = 30)
    {
        var cutoff = clock.GetUtcNow().UtcDateTime.AddMinutes(-Math.Abs(withinMinutes));
        return _sessions.Values
            .Where(s => s.LastActivityUtc >= cutoff)
            .OrderByDescending(s => s.LastActivityUtc)
            .ToList();
    }

    public void EndSessionsStartedBefore(string userId, DateTimeOffset cutoffUtc, SessionEndReason reason, DateTimeOffset? keepSessionStartedAt = null)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return;

        // The user's own device stays signed in when it is the one ending the others: keep its radar entry.
        if (keepSessionStartedAt is null)
            _sessions.TryRemove(userId, out _);
        cutoffs.Apply(userId, new SessionCutoff(cutoffUtc, reason, keepSessionStartedAt));
    }

    public SessionCutoff? GetCutoff(string userId) => cutoffs.Get(userId);
}

/// <summary>
/// Ends a session that started before the user's cutoff: pages sign out and go to the login page, which shows the
/// reason. The reason travels in a one-time TempData value written here, not in the address: a link with a reason in
/// it would let anyone show a "your account was locked" message on the real login page.
/// Hub requests (negotiate and the WebSocket upgrade) get a bare 401: the browser script (hub-connection.js) stops
/// retrying and reloads the page, and that page request signs out and shows the reason. Every request is refused
/// either way, so leaving the cookie for that one reload costs nothing.
/// </summary>
public sealed class ActiveSessionTrackingMiddleware(
    RequestDelegate next,
    IActiveUserSessionTracker tracker,
    ITempDataDictionaryFactory tempDataFactory)
{
    public const string HubsPath = "/hubs";
    public const string LoginPath = "/account/login";

    /// <summary>TempData key the login page reads once.</summary>
    public const string EndedReasonKey = "SessionEndedReason";

    /// <summary>
    /// The page the person is on. A background request (the classroom heartbeat, a live search, a form post) reports
    /// the page that sent it (its own-site Referer), so the admin sessions table never shows «/student/classroom/heartbeat».
    /// The Referer is the browser's own claim: only the same scheme and host:port count, and the path is capped, since
    /// it is kept in memory (or Redis) for every signed-in user and shown to admins for orientation only.
    /// </summary>
    public static string PageShown(HttpContext context)
    {
        var request = context.Request;
        var isPageView = HttpMethods.IsGet(request.Method)
            && request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase);
        if (!isPageView
            && Uri.TryCreate(request.Headers.Referer.ToString(), UriKind.Absolute, out var referer)
            && string.Equals(referer.Scheme, request.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(referer.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase))
            return Capped(referer.AbsolutePath);

        return Capped(request.Path.Value ?? "/");
    }

    public const int MaxPageShownLength = 200;

    private static string Capped(string path) =>
        path.Length <= MaxPageShownLength ? path : path[..(MaxPageShownLength - 1)] + "…";

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!string.IsNullOrWhiteSpace(userId))
            {
                var isHub = context.Request.Path.StartsWithSegments(HubsPath, StringComparison.OrdinalIgnoreCase);

                // The kept session passes here on hub requests too: a 401 would make the page that just turned 2FA on
                // reload over the response that shows the recovery codes. The connection it opens is still aborted at
                // connect by RevokedUserHubFilter, which ignores the kept session; a stolen copy of the cookie fails the
                // security stamp check within 2 minutes.
                if (SessionStartClaim.EndedBy(userId, context.User, tracker) is { } cutoff)
                {
                    if (isHub)
                    {
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return;
                    }

                    await context.SignOutAsync(IdentityConstants.ApplicationScheme);
                    var tempData = tempDataFactory.GetTempData(context);
                    tempData[EndedReasonKey] = ReasonToText(cutoff.Reason);
                    tempData.Save();
                    context.Response.Redirect(LoginPath);
                    return;
                }

                if (!isHub && !context.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase))
                {
                    var path = PageShown(context);
                    var email = context.User.FindFirstValue(ClaimTypes.Email) ?? context.User.Identity.Name ?? "user";
                    var role = context.User.IsInRole(AppRoles.Admin) ? AppRoles.Admin
                             : context.User.IsInRole(AppRoles.Instructor) ? AppRoles.Instructor
                             : AppRoles.Student;

                    var ip = SecuritySanitizer.GetClientIp(context);
                    var ua = context.Request.Headers.UserAgent.ToString();

                    tracker.RecordActivity(userId, email, role, ip, path, ua);
                }
            }
        }

        await next(context);
    }

    public static string ReasonToText(SessionEndReason reason) => reason.ToString().ToLowerInvariant();

    /// <summary>Names only: a number would parse to any enum value.</summary>
    public static SessionEndReason? ReasonFromText(string? value)
        => !string.IsNullOrEmpty(value) && value.All(char.IsAsciiLetter) &&
           Enum.TryParse<SessionEndReason>(value, ignoreCase: true, out var reason)
            ? reason
            : null;
}
