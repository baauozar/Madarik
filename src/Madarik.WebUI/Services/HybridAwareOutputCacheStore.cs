using Madarik.Infrastructure.Caching;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.Caching.Hybrid;
using StackExchange.Redis;

namespace Madarik.WebUI.Services;

/// <summary>
/// Decorator for IOutputCacheStore: every EvictByTagAsync also clears the HybridCache data with the same tag.
/// The problem: controllers cleared the stored HTML ("public") but the repositories store the same data in HybridCache
/// (categories, courses, admin statistics), so a new category did not appear for a minute even in the admin panel.
/// With this decorator the existing 27 call sites stay as they are and become correct.
/// </summary>
/// <remarks>
/// With Redis: the local HybridCache copy on the other servers is cleared through ICacheTagBroadcaster.
/// Redis down never breaks a page: a failed read is a cache miss (the page renders normally), and a failed write or
/// eviction is logged. Each eviction step runs even if an earlier one failed. During an outage every page view would
/// fail and log twice, so after a failure reads and writes skip the store for <see cref="SkipAfterFailure"/>, and only
/// the failure that starts a skip window is logged (with its exception): at most one entry per window.
/// Evictions always try the store: a missed eviction leaves stale pages.
/// </remarks>
public sealed class HybridAwareOutputCacheStore(
    IOutputCacheStore inner,
    HybridCache hybridCache,
    ICacheTagBroadcaster broadcaster,
    TimeProvider clock,
    ILogger<HybridAwareOutputCacheStore> logger) : IOutputCacheStore
{
    public static readonly TimeSpan SkipAfterFailure = TimeSpan.FromSeconds(10);

    /// <summary>UTC ticks until which reads and writes skip the store.</summary>
    private long _skipUntilTicks;

    public async ValueTask EvictByTagAsync(string tag, CancellationToken cancellationToken)
    {
        await TryAsync(() => inner.EvictByTagAsync(tag, cancellationToken), "evict output cache tag", tag);
        await TryAsync(() => hybridCache.RemoveByTagAsync(tag, cancellationToken), "evict data cache tag", tag);

        // Admin panel statistics (number of courses/instructors...) are tagged "admin-stats" only
        var adminStats = string.Equals(tag, "public", StringComparison.Ordinal);
        if (adminStats)
            await TryAsync(() => hybridCache.RemoveByTagAsync("admin-stats", cancellationToken), "evict data cache tag", "admin-stats");

        await TryAsync(() => new ValueTask(broadcaster.PublishAsync(tag, cancellationToken)), "broadcast cache tag", tag);
        if (adminStats)
            await TryAsync(() => new ValueTask(broadcaster.PublishAsync("admin-stats", cancellationToken)), "broadcast cache tag", "admin-stats");
    }

    public async ValueTask<byte[]?> GetAsync(string key, CancellationToken cancellationToken)
    {
        if (IsSkipping())
            return null;

        try
        {
            return await inner.GetAsync(key, cancellationToken);
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            Failed(ex, "read a cached page", key);
            return null;
        }
    }

    public async ValueTask SetAsync(string key, byte[] value, string[]? tags, TimeSpan validFor, CancellationToken cancellationToken)
    {
        if (IsSkipping())
            return;

        try
        {
            await inner.SetAsync(key, value, tags, validFor, cancellationToken);
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            Failed(ex, "store a cached page", key);
        }
    }

    private async ValueTask TryAsync(Func<ValueTask> operation, string action, string subject)
    {
        try
        {
            await operation();
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            Failed(ex, action, subject);
        }
    }

    private bool IsSkipping() => clock.GetUtcNow().UtcTicks < Interlocked.Read(ref _skipUntilTicks);

    private void Failed(Exception ex, string action, string subject)
    {
        var now = clock.GetUtcNow().UtcTicks;
        var skippedUntil = Interlocked.Exchange(ref _skipUntilTicks, now + SkipAfterFailure.Ticks);
        if (now >= skippedUntil)
            logger.LogWarning(ex, "Cache store unavailable: could not {Action} {Subject}. Reads and writes skip it for {Skip}.", action, subject, SkipAfterFailure);
    }

    private static bool IsStoreFailure(Exception ex) => ex is RedisException or TimeoutException;
}
