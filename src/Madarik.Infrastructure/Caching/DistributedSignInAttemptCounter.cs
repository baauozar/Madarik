using System.Text.Json;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;

namespace Madarik.Infrastructure.Caching;

/// <summary>
/// <see cref="ISignInAttemptCounter"/> on IDistributedCache, for one server (with several servers sharing Redis,
/// <see cref="RedisSignInAttemptCounter"/> replaces it with one atomic script per step). The entry holds the count, when
/// its window ends and when a pause ends, and expires from the store on its own. The stripe locks make every
/// read-and-write atomic on this server, so a burst of parallel posts gets at most <see cref="ISignInAttemptCounter.MaxAttempts"/>
/// seats. If the store cannot be reached, <see cref="GetAsync"/> says so (null) and a seat is granted without state;
/// Identity's lockout keeps protecting every account either way.
/// </summary>
public sealed class DistributedSignInAttemptCounter(
    IDistributedCache cache,
    TimeProvider clock,
    ILogger<DistributedSignInAttemptCounter> logger,
    IEmailKeyHasher emailKeys) : ISignInAttemptCounter
{
    private const string Prefix = "signin-attempts:";
    private static readonly SemaphoreSlim[] Stripes = Enumerable.Range(0, 32).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    private sealed record Entry(int Failures, long WindowEndsTicks, long? LockedUntilTicks);

    public async Task<SignInAttempts?> GetAsync(SignInAttemptKey key, CancellationToken ct = default)
    {
        try
        {
            return ToState(await ReadOrThrowAsync(KeyFor(key), ct));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Sign-in attempt store unavailable.");
            return null;
        }
    }

    public async Task<SignInReservation> TryReserveAsync(SignInAttemptKey key, CancellationToken ct = default)
    {
        try
        {
            var (counted, state) = await CountAsync(key, ct);
            return new SignInReservation(counted, state);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Sign-in attempt store unavailable.");
            return new SignInReservation(true, null);
        }
    }

    public async Task<SignInAttempts> RecordFailureAsync(SignInAttemptKey key, CancellationToken ct = default)
    {
        try
        {
            return (await CountAsync(key, ct)).State;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Sign-in attempt store unavailable.");
            return new SignInAttempts(0, null);
        }
    }

    public async Task ReleaseReservationAsync(SignInAttemptKey key, CancellationToken ct = default)
    {
        var storeKey = KeyFor(key);
        var gate = GateFor(storeKey);
        await gate.WaitAsync(ct);
        try
        {
            var now = clock.GetUtcNow().UtcTicks;
            var entry = await ReadOrThrowAsync(storeKey, ct);
            if (entry is null || entry.Failures <= 0 || (entry.WindowEndsTicks <= now && entry.LockedUntilTicks is null))
                return;

            var failures = entry.Failures - 1;
            var lockedUntil = failures >= ISignInAttemptCounter.MaxAttempts ? entry.LockedUntilTicks : null;
            await WriteAsync(storeKey, entry with { Failures = failures, LockedUntilTicks = lockedUntil }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Sign-in attempt store unavailable.");
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task ResetAsync(SignInAttemptKey key, CancellationToken ct = default)
    {
        try
        {
            await cache.RemoveAsync(KeyFor(key), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Sign-in attempt store unavailable.");
        }
    }

    /// <summary>One attempt counted atomically on this server; not counted (false) while the key is paused.</summary>
    private async Task<(bool Counted, SignInAttempts State)> CountAsync(SignInAttemptKey key, CancellationToken ct)
    {
        var storeKey = KeyFor(key);
        var gate = GateFor(storeKey);
        await gate.WaitAsync(ct);
        try
        {
            var now = clock.GetUtcNow();
            var entry = await ReadOrThrowAsync(storeKey, ct);
            if (entry?.LockedUntilTicks is { } locked && locked > now.UtcTicks)
                return (false, ToState(entry));

            var open = entry is { } current && current.WindowEndsTicks > now.UtcTicks && current.Failures > 0 && current.LockedUntilTicks is null;
            var failures = (open ? entry!.Failures : 0) + 1;
            var windowEnds = open ? entry!.WindowEndsTicks : (now + ISignInAttemptCounter.Window).UtcTicks;
            long? lockedUntil = failures >= ISignInAttemptCounter.MaxAttempts ? (now + ISignInAttemptCounter.Lockout).UtcTicks : null;

            var updated = new Entry(failures, windowEnds, lockedUntil);
            await WriteAsync(storeKey, updated, ct);
            return (true, ToState(updated));
        }
        finally
        {
            gate.Release();
        }
    }

    private SignInAttempts ToState(Entry? entry)
    {
        var now = clock.GetUtcNow().UtcTicks;
        if (entry is null)
            return new SignInAttempts(0, null);
        if (entry.LockedUntilTicks is { } locked)
            return locked > now ? new SignInAttempts(entry.Failures, TimeSpan.FromTicks(locked - now)) : new SignInAttempts(0, null);
        return entry.WindowEndsTicks > now ? new SignInAttempts(entry.Failures, null) : new SignInAttempts(0, null);
    }

    private async Task<Entry?> ReadOrThrowAsync(string key, CancellationToken ct)
    {
        var bytes = await cache.GetAsync(key, ct);
        return bytes is null ? null : JsonSerializer.Deserialize<Entry>(bytes);
    }

    private Task WriteAsync(string key, Entry entry, CancellationToken ct)
    {
        var ends = Math.Max(entry.WindowEndsTicks, entry.LockedUntilTicks ?? 0);
        var lifetime = TimeSpan.FromTicks(Math.Max(TimeSpan.TicksPerSecond, ends - clock.GetUtcNow().UtcTicks));
        return cache.SetAsync(key, JsonSerializer.SerializeToUtf8Bytes(entry),
            new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = lifetime }, ct);
    }

    private static SemaphoreSlim GateFor(string key)
        => Stripes[(StringComparer.Ordinal.GetHashCode(key) & int.MaxValue) % Stripes.Length];

    /// <summary>A keyed hash of the typed key (an address as Identity compares it, or an account key), so the store never holds an address or a guessable digest.</summary>
    private string KeyFor(SignInAttemptKey key) => Prefix + emailKeys.Hash(key.Value);
}
