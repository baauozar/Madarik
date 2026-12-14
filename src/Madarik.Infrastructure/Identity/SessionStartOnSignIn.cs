using System.Security.Claims;
using Madarik.Application.Common.Security;
using Microsoft.AspNetCore.Http;

namespace Madarik.Infrastructure.Identity;

/// <summary>
/// Decides the session start time a new sign-in cookie carries. A refresh of the same user's cookie
/// (SignInManager.RefreshSignInAsync after a password change or turning two-factor on or off) keeps the start time of
/// the session it replaces, so it does not become "newer" than a cutoff it should fall under. Only a real sign-in, or a
/// request that called <see cref="StartNewSession"/>, gets the current time.
/// </summary>
public static class SessionStartOnSignIn
{
    private const string NewSessionItem = "madarik:new-session";

    /// <summary>
    /// The next sign-in in this request starts a new session. Used after ending the user's other sessions with a cutoff:
    /// the device that asked stays after the cutoff.
    /// </summary>
    public static void StartNewSession(HttpContext http) => http.Items[NewSessionItem] = true;

    public static bool IsNewSessionRequested(HttpContext http) => http.Items.ContainsKey(NewSessionItem);

    public static void Stamp(HttpContext http, ClaimsPrincipal? signingIn, DateTimeOffset nowUtc)
    {
        if (signingIn is null)
            return;

        if (IsNewSessionRequested(http))
            SessionStartClaim.Remove(signingIn);
        else if (SameUser(http.User, signingIn))
            SessionStartClaim.CopyTo(http.User, signingIn);

        SessionStartClaim.StampIfMissing(signingIn, nowUtc);
    }

    private static bool SameUser(ClaimsPrincipal current, ClaimsPrincipal signingIn)
    {
        if (current.Identity?.IsAuthenticated != true)
            return false;

        var currentId = current.FindFirstValue(ClaimTypes.NameIdentifier);
        return !string.IsNullOrEmpty(currentId) &&
               string.Equals(currentId, signingIn.FindFirstValue(ClaimTypes.NameIdentifier), StringComparison.Ordinal);
    }
}
