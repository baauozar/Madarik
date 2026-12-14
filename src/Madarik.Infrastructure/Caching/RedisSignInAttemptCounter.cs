using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Madarik.Infrastructure.Caching;

/// <summary>
/// <see cref="ISignInAttemptCounter"/> for several servers sharing Redis: every step is one Lua script, so a seat is
/// counted atomically across servers (the cache-based counter read, then wrote, and two servers could both see "not
/// paused"). The hash holds f (attempts), w (window end) and l (pause end), in Unix milliseconds from the app's clock,
/// which a Lua number holds exactly. Store errors behave like <see cref="DistributedSignInAttemptCounter"/>.
/// </summary>
public sealed class RedisSignInAttemptCounter(
    IConnectionMultiplexer redis,
    TimeProvider clock,
    IEmailKeyHasher emailKeys,
    ILogger<RedisSignInAttemptCounter> logger) : ISignInAttemptCounter
{
    private const string Prefix = RedisScaleOut.InstanceName + "signin:";

    // ARGV: now, window, lockout (ms), max. Returns {counted (0/1), attempts, pause end}.
    private const string CountScript = """
        local now = tonumber(ARGV[1])
        local f = tonumber(redis.call('HGET', KEYS[1], 'f') or '0')
        local w = tonumber(redis.call('HGET', KEYS[1], 'w') or '0')
        local l = tonumber(redis.call('HGET', KEYS[1], 'l') or '0')
        if l > now then return {0, f, l} end
        if l > 0 or w <= now or f <= 0 then
          f = 0
          w = now + tonumber(ARGV[2])
        end
        f = f + 1
        if f >= tonumber(ARGV[4]) then l = now + tonumber(ARGV[3]) else l = 0 end
        redis.call('HSET', KEYS[1], 'f', f, 'w', w, 'l', l)
        redis.call('PEXPIRE', KEYS[1], math.max(1000, math.max(w, l) - now))
        return {1, f, l}
        """;

    // ARGV: now, max. Gives one seat back; a pause that seat started is lifted.
    private const string ReleaseScript = """
        local now = tonumber(ARGV[1])
        local f = tonumber(redis.call('HGET', KEYS[1], 'f') or '0')
        if f <= 0 then return 0 end
        f = f - 1
        redis.call('HSET', KEYS[1], 'f', f)
        if f < tonumber(ARGV[2]) then redis.call('HSET', KEYS[1], 'l', 0) end
        return 1
        """;

    public async Task<SignInAttempts?> GetAsync(SignInAttemptKey key, CancellationToken ct = default)
    {
        try
        {
            var values = await redis.GetDatabase().HashGetAsync(KeyFor(key), ["f", "w", "l"]);
            return ToState(AsLong(values[0]), AsLong(values[1]), AsLong(values[2]));
        }
        catch (Exception ex) when (IsStoreError(ex))
        {
            logger.LogWarning(ex, "Sign-in attempt store unavailable.");
            return null;
        }
    }

    public async Task<SignInReservation> TryReserveAsync(SignInAttemptKey key, CancellationToken ct = default)
    {
        try
        {
            var (counted, state) = await CountAsync(key);
            return new SignInReservation(counted, state);
        }
        catch (Exception ex) when (IsStoreError(ex))
        {
            logger.LogWarning(ex, "Sign-in attempt store unavailable.");
            return new SignInReservation(true, null);
        }
    }

    public async Task<SignInAttempts> RecordFailureAsync(SignInAttemptKey key, CancellationToken ct = default)
    {
        try
        {
            return (await CountAsync(key)).State;
        }
        catch (Exception ex) when (IsStoreError(ex))
        {
            logger.LogWarning(ex, "Sign-in attempt store unavailable.");
            return new SignInAttempts(0, null);
        }
    }

    public async Task ReleaseReservationAsync(SignInAttemptKey key, CancellationToken ct = default)
    {
        try
        {
            await redis.GetDatabase().ScriptEvaluateAsync(ReleaseScript, [KeyFor(key)],
                [NowMs(), ISignInAttemptCounter.MaxAttempts]);
        }
        catch (Exception ex) when (IsStoreError(ex))
        {
            logger.LogWarning(ex, "Sign-in attempt store unavailable.");
        }
    }

    public async Task ResetAsync(SignInAttemptKey key, CancellationToken ct = default)
    {
        try
        {
            await redis.GetDatabase().KeyDeleteAsync(KeyFor(key));
        }
        catch (Exception ex) when (IsStoreError(ex))
        {
            logger.LogWarning(ex, "Sign-in attempt store unavailable.");
        }
    }

    private async Task<(bool Counted, SignInAttempts State)> CountAsync(SignInAttemptKey key)
    {
        var result = (RedisResult[])(await redis.GetDatabase().ScriptEvaluateAsync(CountScript, [KeyFor(key)],
        [
            NowMs(),
            (long)ISignInAttemptCounter.Window.TotalMilliseconds,
            (long)ISignInAttemptCounter.Lockout.TotalMilliseconds,
            ISignInAttemptCounter.MaxAttempts,
        ]))!;
        var failures = (long)result[1];
        var lockedUntil = (long)result[2];
        return ((long)result[0] == 1, ToState(failures, long.MaxValue, lockedUntil));
    }

    private SignInAttempts ToState(long failures, long windowEnds, long lockedUntil)
    {
        var now = NowMs();
        if (lockedUntil > 0)
            return lockedUntil > now ? new SignInAttempts((int)failures, TimeSpan.FromMilliseconds(lockedUntil - now)) : new SignInAttempts(0, null);
        return windowEnds > now ? new SignInAttempts((int)failures, null) : new SignInAttempts(0, null);
    }

    private long NowMs() => clock.GetUtcNow().ToUnixTimeMilliseconds();

    private static long AsLong(RedisValue value) => value.HasValue && long.TryParse((string?)value, out var n) ? n : 0;

    private static bool IsStoreError(Exception ex) => ex is RedisException or TimeoutException or ObjectDisposedException;

    private RedisKey KeyFor(SignInAttemptKey key) => Prefix + emailKeys.Hash(key.Value);
}
