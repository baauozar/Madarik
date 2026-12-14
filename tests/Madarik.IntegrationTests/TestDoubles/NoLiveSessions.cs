using Madarik.Application.Common.Interfaces;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>Records whose live connections were asked to end, instead of SignalR.</summary>
public sealed class NoLiveSessions : ILiveSessionTerminator
{
    public List<string> Ended { get; } = [];

    public Task EndLiveSessionsAsync(string userId, CancellationToken ct = default)
    {
        Ended.Add(userId);
        return Task.CompletedTask;
    }
}
