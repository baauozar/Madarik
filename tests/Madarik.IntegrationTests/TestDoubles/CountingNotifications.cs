using Madarik.Application.Common.Interfaces;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>Live notices that go nowhere, counted (Sent) for a test that asserts whether one was sent.</summary>
public sealed class CountingNotifications : IRealtimeNotificationService
{
    public int Sent { get; private set; }

    public Task BroadcastToAdminsAsync(string eventType, string messageEn, string messageAr, CancellationToken ct = default) { Sent++; return Task.CompletedTask; }
    public Task NotifyUserAsync(string applicationUserId, string eventType, string messageEn, string messageAr, CancellationToken ct = default) { Sent++; return Task.CompletedTask; }
    public Task NotifyUsersAsync(IReadOnlyList<string> applicationUserIds, string eventType, string messageEn, string messageAr, CancellationToken ct = default) { Sent++; return Task.CompletedTask; }
}
