using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Microsoft.AspNetCore.Http;

namespace Madarik.Infrastructure.Identity;

/// <summary>
/// Ends sessions after an owner's own security step (sign-out, a password change, an email change). Rotating the
/// security stamp alone left two gaps: a copied cookie stayed valid until the next stamp check (up to 2 minutes, and
/// a re-issued cookie could skip it), and an open hub WebSocket makes no new request, so it was never checked at all.
/// A session cutoff ends the page requests at once on every server, and the live-session terminator ends the sockets.
/// </summary>
public sealed class AccountSessionEnder(
    IActiveUserSessionTracker sessions,
    ILiveSessionTerminator liveSessions,
    TimeProvider clock)
{
    /// <summary>Every session of the user, this one included.</summary>
    public async Task EndAllAsync(string userId, SessionEndReason reason = SessionEndReason.SignedOutEverywhere)
    {
        sessions.EndSessionsStartedBefore(userId, clock.GetUtcNow(), reason);
        await liveSessions.EndLiveSessionsAsync(userId, CancellationToken.None);
    }

    /// <summary>
    /// Every other session; this device stays (the cutoff keeps the session it is in, and the next sign-in of this
    /// request starts a fresh one after the cutoff). Open hub connections all end, this tab's included: the cutoff never
    /// keeps a hub connection, and the page reconnects.
    /// </summary>
    public async Task EndOthersKeepingThisOneAsync(HttpContext http, string userId)
    {
        sessions.EndSessionsStartedBefore(userId, clock.GetUtcNow(), SessionEndReason.SignedOutEverywhere,
            keepSessionStartedAt: SessionStartClaim.Read(http.User) ?? SessionCutoff.LegacySessionStart);
        SessionStartOnSignIn.StartNewSession(http);
        await liveSessions.EndLiveSessionsAsync(userId, CancellationToken.None);
    }
}
