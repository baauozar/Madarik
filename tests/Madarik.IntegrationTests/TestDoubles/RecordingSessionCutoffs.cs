using Madarik.Application.Common.Interfaces;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>Records each session cutoff asked for (user, time, reason), with no session radar.</summary>
public sealed class RecordingSessionCutoffs : IActiveUserSessionTracker
{
    public List<(string UserId, DateTimeOffset CutoffUtc, SessionEndReason Reason)> Ended { get; } = [];

    public void RecordActivity(string userId, string userEmail, string roleBadge, string ipAddress, string path, string userAgent) { }
    public IReadOnlyList<ActiveUserSessionDto> GetActiveSessions(int withinMinutes = 30) => [];
    public void EndSessionsStartedBefore(string userId, DateTimeOffset cutoffUtc, SessionEndReason reason, DateTimeOffset? keepSessionStartedAt = null)
        => Ended.Add((userId, cutoffUtc, reason));
    public SessionCutoff? GetCutoff(string userId) => null;
}
