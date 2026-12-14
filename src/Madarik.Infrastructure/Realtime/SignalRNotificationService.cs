using Madarik.Application.Common.Interfaces;
using Microsoft.AspNetCore.SignalR;

namespace Madarik.Infrastructure.Realtime;

public sealed class SignalRNotificationService(
    IHubContext<MadarikNotificationHub> hubContext,
    TimeProvider timeProvider) : IRealtimeNotificationService
{
    public const string AdminsGroup = "AdminsGroup";
    public const string UserMethod = "ReceiveUserNotification";
    public const string AdminMethod = "ReceiveAdminNotification";

    public Task BroadcastToAdminsAsync(string eventType, string messageEn, string messageAr, CancellationToken ct = default)
        => hubContext.Clients.Group(AdminsGroup).SendAsync(AdminMethod, Payload(eventType, messageEn, messageAr), ct);

    public Task NotifyUserAsync(string applicationUserId, string eventType, string messageEn, string messageAr, CancellationToken ct = default)
        => hubContext.Clients.User(applicationUserId).SendAsync(UserMethod, Payload(eventType, messageEn, messageAr), ct);

    // One message for all recipients (an announcement to every student of the course) instead of a loop with one request per student.
    public Task NotifyUsersAsync(IReadOnlyList<string> applicationUserIds, string eventType, string messageEn, string messageAr, CancellationToken ct = default)
        => applicationUserIds.Count == 0
            ? Task.CompletedTask
            : hubContext.Clients.Users(applicationUserIds).SendAsync(UserMethod, Payload(eventType, messageEn, messageAr), ct);

    private object Payload(string eventType, string messageEn, string messageAr) => new
    {
        EventType = eventType,
        MessageEn = messageEn,
        MessageAr = messageAr,
        TimestampUtc = timeProvider.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")
    };
}
