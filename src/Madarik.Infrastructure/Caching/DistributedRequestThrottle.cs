using Madarik.Application.Common.Interfaces;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;

namespace Madarik.Infrastructure.Caching;

/// <summary>
/// IRequestThrottle on top of IDistributedCache, for one server (with several servers sharing Redis,
/// <see cref="RedisRequestThrottle"/> replaces it). The value = the time the reservation ends (ticks) and the holder,
/// and the key expires automatically from the store. A local lock per key (stripes chosen by the hash) makes the
/// read-and-write atomic on this server, without one user's request waiting for another user's request.
/// If the store cannot be reached, a nuisance limit (<see cref="TryAcquireAsync"/>) is allowed and a warning is logged,
/// while a lock (<see cref="TryLockAsync"/>) is refused.
/// </summary>
public sealed class DistributedRequestThrottle(
    IDistributedCache cache,
    TimeProvider clock,
    ILogger<DistributedRequestThrottle> logger) : IRequestThrottle
{
    private const string Prefix = "throttle:";
    private const int TicksLength = sizeof(long);
    private static readonly SemaphoreSlim[] Stripes = CreateStripes(64);

    public Task<ThrottleResult> TryAcquireAsync(string key, TimeSpan window, CancellationToken ct = default)
        => ReserveAsync(key, window, failClosed: false, ct);

    public Task<ThrottleResult> TryLockAsync(string key, TimeSpan window, CancellationToken ct = default)
        => ReserveAsync(key, window, failClosed: true, ct);

    private async Task<ThrottleResult> ReserveAsync(string key, TimeSpan window, bool failClosed, CancellationToken ct)
    {
        var cacheKey = Prefix + key;
        var now = clock.GetUtcNow();
        var gate = GateFor(cacheKey);

        await gate.WaitAsync(ct);
        try
        {
            var existing = await cache.GetAsync(cacheKey, ct);
            if (existing is { Length: >= TicksLength })
            {
                var until = new DateTimeOffset(BitConverter.ToInt64(existing, 0), TimeSpan.Zero);
                if (until > now)
                    return new ThrottleResult(false, until - now);
            }

            var holder = Guid.NewGuid();
            var expiresAt = now + window;
            await cache.SetAsync(cacheKey, [.. BitConverter.GetBytes(expiresAt.UtcTicks), .. holder.ToByteArray()],
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = window }, ct);
            return new ThrottleResult(true, TimeSpan.Zero) { Holder = holder.ToString("N") };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (failClosed)
            {
                logger.LogWarning(ex, "Request throttle store unavailable; refusing the lock {Key}.", key);
                return new ThrottleResult(false, window);
            }

            logger.LogWarning(ex, "Request throttle store unavailable; allowing {Key}.", key);
            return new ThrottleResult(true, TimeSpan.Zero);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<bool> IsHeldAsync(string key, CancellationToken ct = default)
    {
        try
        {
            var existing = await cache.GetAsync(Prefix + key, ct);
            return existing is { Length: >= TicksLength }
                && new DateTimeOffset(BitConverter.ToInt64(existing, 0), TimeSpan.Zero) > clock.GetUtcNow();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Request throttle store unavailable; {Key} reads as free.", key);
            return false;
        }
    }

    public async Task ReleaseAsync(string key, CancellationToken ct = default)
    {
        try
        {
            await cache.RemoveAsync(Prefix + key, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Request throttle store unavailable; could not release {Key}.", key);
        }
    }

    public async Task ReleaseAsync(string key, string? holder, CancellationToken ct = default)
    {
        if (holder is null || !Guid.TryParseExact(holder, "N", out var expected))
        {
            await ReleaseAsync(key, ct);
            return;
        }

        var cacheKey = Prefix + key;
        var gate = GateFor(cacheKey);
        await gate.WaitAsync(ct);
        try
        {
            var existing = await cache.GetAsync(cacheKey, ct);
            if (existing is { Length: TicksLength + 16 } && new Guid(existing.AsSpan(TicksLength)) == expected)
                await cache.RemoveAsync(cacheKey, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Request throttle store unavailable; could not release {Key}.", key);
        }
        finally
        {
            gate.Release();
        }
    }

    private static SemaphoreSlim GateFor(string cacheKey)
        => Stripes[(StringComparer.Ordinal.GetHashCode(cacheKey) & int.MaxValue) % Stripes.Length];

    private static SemaphoreSlim[] CreateStripes(int count)
    {
        var stripes = new SemaphoreSlim[count];
        for (var i = 0; i < count; i++)
            stripes[i] = new SemaphoreSlim(1, 1);
        return stripes;
    }
}
