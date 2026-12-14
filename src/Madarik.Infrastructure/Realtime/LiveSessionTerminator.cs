using Madarik.Application.Common.Interfaces;
using Madarik.Infrastructure.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace Madarik.Infrastructure.Realtime;

/// <summary>
/// Sends the user <see cref="SessionEndedMethod"/> on both hubs (the page closes the connection and reloads, so the user is signed out), and removes
/// their connections from every course lounge on the server side, so a client that ignores the signal receives no lounge messages afterwards. With Redis,
/// Clients.User and RemoveFromGroupAsync reach a connection on another server. Any later call is refused by <see cref="RevokedUserHubFilter"/>.
/// </summary>
public sealed class LiveSessionTerminator(
    IHubContext<MadarikNotificationHub> notifications,
    IHubContext<CourseChatHub> lounge,
    ICourseChatConnections connections,
    ILogger<LiveSessionTerminator> logger) : ILiveSessionTerminator
{
    public const string SessionEndedMethod = "SessionEnded";

    public async Task EndLiveSessionsAsync(string userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return;

        try
        {
            foreach (var (connectionId, courseId) in await connections.MembershipsOfAsync(userId))
            {
                await lounge.Groups.RemoveFromGroupAsync(connectionId, CourseChatGroups.GroupName(courseId), ct);
                await connections.RemoveAsync(connectionId, courseId, userId);
            }

            await notifications.Clients.User(userId).SendAsync(SessionEndedMethod, ct);
            await lounge.Clients.User(userId).SendAsync(SessionEndedMethod, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not end the live connections of user {UserId}; the next request is still refused.", userId);
        }
    }
}
