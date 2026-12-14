namespace Madarik.Application.Common.Interfaces;

/// <summary>
/// Ends the open real-time connections of a user who was locked or deleted: <see cref="IActiveUserSessionTracker"/> blocks the next request,
/// but an open WebSocket sends no new request, so it kept receiving notifications and lounge messages until the user closed the tab.
/// Never throws: a failure to send is logged, and the lock itself was already saved.
/// </summary>
public interface ILiveSessionTerminator
{
    Task EndLiveSessionsAsync(string userId, CancellationToken ct = default);
}
