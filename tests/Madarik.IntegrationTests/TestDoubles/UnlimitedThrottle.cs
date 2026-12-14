using Madarik.Application.Common.Interfaces;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>A limit that never rejects: for tests that do not check the limits themselves.</summary>
public sealed class UnlimitedThrottle : IRequestThrottle
{
    public static readonly UnlimitedThrottle Instance = new();

    public Task<ThrottleResult> TryAcquireAsync(string key, TimeSpan window, CancellationToken ct = default)
        => Task.FromResult(new ThrottleResult(true, TimeSpan.Zero));

    public Task ReleaseAsync(string key, CancellationToken ct = default) => Task.CompletedTask;

    public Task<bool> IsHeldAsync(string key, CancellationToken ct = default) => Task.FromResult(false);
}
