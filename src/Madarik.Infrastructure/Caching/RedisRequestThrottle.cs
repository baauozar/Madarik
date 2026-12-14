using Madarik.Application.Common.Interfaces;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Madarik.Infrastructure.Caching;

/// <summary>
/// IRequestThrottle for several servers sharing Redis. A reservation is one atomic SET NX with an expiry, so two servers
/// can never both take the same key (the cache-based throttle read and then wrote, and only one server's lock stood between
/// the two). The value is the holder's token; releasing with a token deletes the key only while it still holds that token.
/// Store errors: a nuisance limit is allowed, a lock is refused (see <see cref="IRequestThrottle.TryLockAsync"/>).
/// </summary>
public sealed class RedisRequestThrottle(IConnectionMultiplexer redis, ILogger<RedisRequestThrottle> logger) : IRequestThrottle
{
    private const string Prefix = RedisScaleOut.InstanceName + "rt:";

    private const string ReleaseIfHolderScript =
        "if redis.call('get', KEYS[1]) == ARGV[1] then return redis.call('del', KEYS[1]) else return 0 end";

    public Task<ThrottleResult> TryAcquireAsync(string key, TimeSpan window, CancellationToken ct = default)
        => ReserveAsync(key, window, failClosed: false);

    public Task<ThrottleResult> TryLockAsync(string key, TimeSpan window, CancellationToken ct = default)
        => ReserveAsync(key, window, failClosed: true);

    private async Task<ThrottleResult> ReserveAsync(string key, TimeSpan window, bool failClosed)
    {
        var redisKey = (RedisKey)(Prefix + key);
        var holder = Guid.NewGuid().ToString("N");
        try
        {
            var db = redis.GetDatabase();
            if (await db.StringSetAsync(redisKey, holder, window, When.NotExists))
                return new ThrottleResult(true, TimeSpan.Zero) { Holder = holder };

            var left = await db.KeyTimeToLiveAsync(redisKey);
            return new ThrottleResult(false, left is { } ttl && ttl > TimeSpan.Zero ? ttl : TimeSpan.FromSeconds(1));
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException or ObjectDisposedException)
        {
            if (failClosed)
            {
                logger.LogWarning(ex, "Redis unavailable; refusing the lock {Key}.", key);
                return new ThrottleResult(false, window);
            }

            logger.LogWarning(ex, "Redis unavailable; allowing {Key}.", key);
            return new ThrottleResult(true, TimeSpan.Zero);
        }
    }

    public async Task<bool> IsHeldAsync(string key, CancellationToken ct = default)
    {
        try
        {
            return await redis.GetDatabase().KeyExistsAsync(Prefix + key);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException or ObjectDisposedException)
        {
            logger.LogWarning(ex, "Redis unavailable; {Key} reads as free.", key);
            return false;
        }
    }

    public async Task ReleaseAsync(string key, CancellationToken ct = default)
    {
        try
        {
            await redis.GetDatabase().KeyDeleteAsync(Prefix + key);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException or ObjectDisposedException)
        {
            logger.LogWarning(ex, "Redis unavailable; could not release {Key}.", key);
        }
    }

    public async Task ReleaseAsync(string key, string? holder, CancellationToken ct = default)
    {
        if (holder is null)
        {
            await ReleaseAsync(key, ct);
            return;
        }

        try
        {
            await redis.GetDatabase().ScriptEvaluateAsync(ReleaseIfHolderScript, [(RedisKey)(Prefix + key)], [holder]);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException or ObjectDisposedException)
        {
            logger.LogWarning(ex, "Redis unavailable; could not release {Key}.", key);
        }
    }
}
