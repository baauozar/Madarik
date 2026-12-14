namespace Madarik.Application.Common.Interfaces;

/// <summary>
/// Real-time notifications over SignalR. The message is sent in both languages and the page shows the one that matches its language (Scripts/realtime.js),
/// because the user may open the site in a language other than their saved email language.
/// </summary>
public interface IRealtimeNotificationService
{
    Task BroadcastToAdminsAsync(string eventType, string messageEn, string messageAr, CancellationToken ct = default);
    Task NotifyUserAsync(string applicationUserId, string eventType, string messageEn, string messageAr, CancellationToken ct = default);
    Task NotifyUsersAsync(IReadOnlyList<string> applicationUserIds, string eventType, string messageEn, string messageAr, CancellationToken ct = default);
}
