using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using StackExchange.Redis;

namespace Madarik.Infrastructure.Identity;

/// <summary>
/// Remembers one-time codes that were already accepted. <see cref="TryClaimAsync"/> is atomic: of two claims of the same
/// key, exactly one returns true. A shared store throws when it cannot be reached (the caller decides what that means);
/// it never answers "not used" by default.
/// </summary>
public interface IUsedOneTimeCodes
{
    Task<bool> TryClaimAsync(string key, TimeSpan memory, CancellationToken ct = default);
}

/// <summary>
/// This server's own memory of used codes. Always consulted first, so a code is refused twice on one server even while the
/// shared store (Redis) is down. On one server it is the whole store.
/// </summary>
public sealed class LocalUsedOneTimeCodes(TimeProvider clock) : IUsedOneTimeCodes
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _until = new(StringComparer.Ordinal);
    private int _claims;

    public Task<bool> TryClaimAsync(string key, TimeSpan memory, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        if (Interlocked.Increment(ref _claims) % 256 == 0)
            foreach (var expired in _until.Where(e => e.Value <= now).Select(e => e.Key).ToList())
                _until.TryRemove(expired, out _);

        var claimed = false;
        _until.AddOrUpdate(key,
            _ => { claimed = true; return now + memory; },
            (_, until) =>
            {
                if (until > now)
                {
                    claimed = false;
                    return until;
                }
                claimed = true;
                return now + memory;
            });
        return Task.FromResult(claimed);
    }
}

/// <summary>The shared memory for several servers: one atomic SET NX with an expiry (no read-then-write race).</summary>
public sealed class RedisUsedOneTimeCodes(IConnectionMultiplexer redis) : IUsedOneTimeCodes
{
    public Task<bool> TryClaimAsync(string key, TimeSpan memory, CancellationToken ct = default)
        => redis.GetDatabase().StringSetAsync(Caching.RedisScaleOut.InstanceName + key, 1, memory, When.NotExists);
}

public static class UsedOneTimeCodeKeys
{
    /// <summary>
    /// A digest of the account and the code: the key (which may reach a log line or the Redis keyspace) never holds the
    /// digits of a code that is still valid.
    /// </summary>
    public static string Authenticator(string userId, string digits)
        => "totp-used:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{userId}:{digits}")));
}
