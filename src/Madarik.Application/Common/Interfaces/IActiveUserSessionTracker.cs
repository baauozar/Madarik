namespace Madarik.Application.Common.Interfaces;

public sealed record ActiveUserSessionDto(
    string UserId,
    string UserEmail,
    string RoleBadge,
    string IpAddress,
    string LastPath,
    string UserAgentShort,
    DateTime LastActivityUtc)
{
    public bool IsOnlineAt(DateTime nowUtc) => (nowUtc - LastActivityUtc).TotalMinutes <= 5;
}

/// <summary>Why a user's sessions were ended. The login page shows a message per reason.</summary>
public enum SessionEndReason
{
    Locked,
    Deleted,
    RolesChanged,
    /// <summary>
    /// The user's other sessions were ended: they turned on two-factor authentication, a staff member turned it off, or
    /// an admin reset it.
    /// </summary>
    SignedOutEverywhere
}

/// <summary>
/// Every session of the user that started before <see cref="CutoffUtc"/> is over. A sign-in after the cutoff starts a new
/// session and is not affected.
/// </summary>
/// <param name="KeepSessionStartedAt">
/// The one session whose page requests stay: the device that asked to end the others (turning on two-factor
/// authentication). Its browser still sends the old cookie until the response with the new one arrives.
/// <see cref="LegacySessionStart"/> keeps a cookie that has no start time. Hub connections never get this exemption
/// (<see cref="EndsIgnoringKeep"/>): it is keyed on a cookie value, so a copy of the cookie would keep a live connection.
/// </param>
public sealed record SessionCutoff(DateTimeOffset CutoffUtc, SessionEndReason Reason, DateTimeOffset? KeepSessionStartedAt = null)
{
    /// <summary>
    /// The kept session is a cookie issued before session start times existed. Other such cookies of the user are
    /// kept too; the security stamp rotated with the cutoff still signs them out within 2 minutes.
    /// </summary>
    public static readonly DateTimeOffset LegacySessionStart = DateTimeOffset.MinValue;

    /// <summary>Whether a page request of this session is refused.</summary>
    /// <param name="sessionStartUtc">null for a cookie issued before session start times existed: it is treated as old.</param>
    public bool Ends(DateTimeOffset? sessionStartUtc)
        => sessionStartUtc is { } start
            ? start.UtcTicks < CutoffUtc.UtcTicks && start.UtcTicks != KeepSessionStartedAt?.UtcTicks
            : KeepSessionStartedAt != LegacySessionStart;

    /// <summary>Whether a hub connection of this session is refused or aborted: the kept session gets no exemption.</summary>
    public bool EndsIgnoringKeep(DateTimeOffset? sessionStartUtc)
        => sessionStartUtc is not { } start || start.UtcTicks < CutoffUtc.UtcTicks;

    /// <summary>
    /// Two cutoffs of the same user: the later one wins, but its kept session does not survive when the earlier cutoff
    /// already ended it (a kick that arrived first must not be undone by a later "end my other sessions").
    /// Equal times keep <paramref name="known"/>.
    /// </summary>
    public static SessionCutoff Merge(SessionCutoff known, SessionCutoff incoming)
    {
        var (later, earlier) = incoming.CutoffUtc.UtcTicks > known.CutoffUtc.UtcTicks ? (incoming, known) : (known, incoming);
        return later.KeepSessionStartedAt is { } keep && earlier.Ends(keep == LegacySessionStart ? null : keep)
            ? later with { KeepSessionStartedAt = null }
            : later;
    }
}

public interface IActiveUserSessionTracker
{
    void RecordActivity(
        string userId,
        string userEmail,
        string roleBadge,
        string ipAddress,
        string path,
        string userAgent);

    IReadOnlyList<ActiveUserSessionDto> GetActiveSessions(int withinMinutes = 30);

    /// <summary>
    /// Ends every session of the user that started before <paramref name="cutoffUtc"/> on every server. Call
    /// <see cref="ILiveSessionTerminator.EndLiveSessionsAsync"/> right after it so open WebSockets end too (the hub
    /// connections of ended sessions are also aborted on every server when the cutoff arrives there).
    /// </summary>
    /// <param name="keepSessionStartedAt">
    /// The session start time of the one session whose page requests stay (its radar entry stays too), if any;
    /// <see cref="SessionCutoff.LegacySessionStart"/> for a cookie without one.
    /// </param>
    void EndSessionsStartedBefore(string userId, DateTimeOffset cutoffUtc, SessionEndReason reason, DateTimeOffset? keepSessionStartedAt = null);

    /// <summary>The latest cutoff known for the user, or null. Read on every request: never does network I/O.</summary>
    SessionCutoff? GetCutoff(string userId);
}
