using Madarik.Application.Common.Interfaces;
using Madarik.Infrastructure.Hubs;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Security;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Madarik.Infrastructure.Caching;

/// <summary>
/// HybridCache keeps a local copy on each server (L1). Evicting a tag clears Redis (L2) and this server's copy only,
/// so the other servers would serve stale catalog data for up to 5 minutes. Every eviction is published here and each
/// server clears its own copy.
/// </summary>
public interface ICacheTagBroadcaster
{
    Task PublishAsync(string tag, CancellationToken ct);
}

public sealed class NoOpCacheTagBroadcaster : ICacheTagBroadcaster
{
    public Task PublishAsync(string tag, CancellationToken ct) => Task.CompletedTask;
}

public sealed class RedisCacheTagBroadcaster(IConnectionMultiplexer redis) : ICacheTagBroadcaster
{
    public static readonly RedisChannel Channel = RedisChannel.Literal("cache:evict-tag");

    public Task PublishAsync(string tag, CancellationToken ct) => redis.GetSubscriber().PublishAsync(Channel, tag);
}

/// <summary>
/// Subscribing never fails the site's start: while Redis is unreachable it retries in the background (5 s, doubling up
/// to 60 s). Once subscribed, the connection restores the subscription by itself after an outage.
/// </summary>
internal static class RedisSubscription
{
    public static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan MaxRetry = TimeSpan.FromSeconds(60);

    /// <returns>false when the host stopped before the subscription succeeded.</returns>
    public static async Task<bool> SubscribeWithRetryAsync(
        IConnectionMultiplexer redis, RedisChannel channel, Action<RedisChannel, RedisValue> handler, ILogger logger, CancellationToken ct)
    {
        var subscriber = redis.GetSubscriber();
        var delay = FirstRetry;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await subscriber.SubscribeAsync(channel, handler);
                return true;
            }
            catch (Exception ex) when (ex is RedisException or TimeoutException)
            {
                logger.LogWarning(ex, "Redis unavailable: subscribing to {Channel} again in {Delay}.", channel.ToString(), delay);
                // A failed SUBSCRIBE leaves the handler registered on the connection; drop it so the retry does not add it twice.
                Forget(subscriber, channel, handler);
            }

            try
            {
                await Task.Delay(delay, ct);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            delay = delay * 2 > MaxRetry ? MaxRetry : delay * 2;
        }
        return false;
    }

    /// <summary>Removes only this handler: the connection is shared, so a bare Unsubscribe would drop other subscribers too.</summary>
    public static void Forget(ISubscriber subscriber, RedisChannel channel, Action<RedisChannel, RedisValue> handler)
    {
        try
        {
            subscriber.Unsubscribe(channel, handler, CommandFlags.FireAndForget);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            // The handler is removed locally before the server is told; a failed UNSUBSCRIBE changes nothing here.
        }
    }
}

/// <remarks>
/// HybridCache is resolved per message, not injected: with the Redis cache built from a connection factory, the instance
/// a hosted service receives while the host builds them is not the singleton the pages use (seen on .NET 10.0.15), so
/// evicting on it would clear nothing.
/// </remarks>
public sealed class RedisCacheTagSubscriber(
    IConnectionMultiplexer redis,
    IServiceProvider services,
    ILogger<RedisCacheTagSubscriber> logger) : BackgroundService
{
    private Action<RedisChannel, RedisValue>? _subscribed;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();   // host start never waits on Redis
        redis.ConnectionRestored += OnConnectionRestored;
        _subscribed = (_, tag) => { var eviction = EvictAsync(tag.ToString()); };
        await RedisSubscription.SubscribeWithRetryAsync(redis, RedisCacheTagBroadcaster.Channel, _subscribed, logger, stoppingToken);
    }

    // Evictions broadcast while this server was cut off never arrived, and evictions written meanwhile may have failed:
    // drop everything visitors see. Through the output cache store (when the site has one) that clears the cached pages,
    // the data cache and the admin statistics, and tells the other servers to drop their local copies too.
    private void OnConnectionRestored(object? sender, ConnectionFailedEventArgs e) => _ = EvictAfterOutageAsync();

    internal async Task EvictAfterOutageAsync()
    {
        try
        {
            // Resolved here, not injected: the output cache store is registered by WebUI (a host without pages has none),
            // and like HybridCache (see the class remarks) it must be the singleton the pages use.
            if (services.GetService<IOutputCacheStore>() is { } pages)
            {
                await pages.EvictByTagAsync("public", CancellationToken.None);
                return;
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not clear the cached pages after the Redis connection came back.");
        }

        await EvictAsync("public");
        await EvictAsync("admin-stats");
    }

    /// <summary>Never throws: it runs from a Redis callback that nothing awaits.</summary>
    internal async Task EvictAsync(string tag)
    {
        try
        {
            await services.GetRequiredService<HybridCache>().RemoveByTagAsync(tag);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not evict a broadcast cache tag.");
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        redis.ConnectionRestored -= OnConnectionRestored;
        if (_subscribed is not null)
            RedisSubscription.Forget(redis.GetSubscriber(), RedisCacheTagBroadcaster.Channel, _subscribed);
        await base.StopAsync(cancellationToken);
    }
}

/// <summary>
/// Copies session cutoffs between servers into this server's <see cref="SessionCutoffStore"/>: applies each published
/// kick at once, and reloads the whole hash at start, once the subscription is in place, when the connection comes back
/// and every 60 seconds (a message sent while this server was cut off is not lost). Each reload first shares the kicks
/// this server could not share while Redis was down (<see cref="RedisActiveUserSessionTracker.ShareUnsharedCutoffs"/>).
/// Expired and malformed entries are removed from the hash on reload, only if nobody rewrote them meanwhile
/// (<see cref="DeleteIfUnchangedScript"/>); future-dated ones are refused here but left for servers whose clock agrees.
/// Never fails the site's start, and an unexpected error never stops the loop; while Redis is down the cutoffs already
/// known keep applying.
/// </summary>
public sealed class RedisSessionCutoffSync(
    IConnectionMultiplexer redis,
    SessionCutoffStore cutoffs,
    RedisActiveUserSessionTracker tracker,
    ILogger<RedisSessionCutoffSync> logger) : BackgroundService
{
    /// <summary>
    /// Deletes each (field, value) pair from the hash only while the field still holds that value. A plain HDEL of the
    /// fields read by HGETALL could delete a fresh kick another server wrote between the read and the delete.
    /// </summary>
    internal const string DeleteIfUnchangedScript = """
        local removed = 0
        for i = 1, #ARGV, 2 do
          if redis.call('HGET', KEYS[1], ARGV[i]) == ARGV[i + 1] then
            removed = removed + redis.call('HDEL', KEYS[1], ARGV[i])
          end
        end
        return removed
        """;

    /// <returns>How many fields were deleted.</returns>
    internal static async Task<long> DeleteIfUnchangedAsync(IDatabase db, RedisKey hashKey, IReadOnlyCollection<HashEntry> entries)
    {
        if (entries.Count == 0)
            return 0;

        var pairs = entries.SelectMany(e => new[] { e.Name, e.Value }).ToArray();
        return (long)await db.ScriptEvaluateAsync(DeleteIfUnchangedScript, [hashKey], pairs);
    }

    public static readonly TimeSpan ReloadInterval = TimeSpan.FromSeconds(60);

    private readonly SemaphoreSlim _reloadNow = new(0, 1);
    private Action<RedisChannel, RedisValue>? _handler;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();   // host start never waits on Redis
        redis.ConnectionRestored += OnConnectionRestored;
        _handler = (_, message) => ApplyMessage(message.ToString());
        var subscribing = SubscribeThenReloadAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            await ReloadAsync();
            try
            {
                await _reloadNow.WaitAsync(ReloadInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        await subscribing;
    }

    // A kick published between the first reload and the subscription would otherwise wait for the next 60-second reload.
    private async Task SubscribeThenReloadAsync(CancellationToken stoppingToken)
    {
        if (await RedisSubscription.SubscribeWithRetryAsync(
                redis, RedisActiveUserSessionTracker.CutoffChannel, _handler!, logger, stoppingToken))
            RequestReload();
    }

    private void OnConnectionRestored(object? sender, ConnectionFailedEventArgs e) => RequestReload();

    private void RequestReload()
    {
        try
        {
            _reloadNow.Release();
        }
        catch (SemaphoreFullException)
        {
            // A reload is already due.
        }
        catch (ObjectDisposedException)
        {
            // The host is stopping.
        }
    }

    internal void ApplyMessage(string message)
    {
        if (RedisActiveUserSessionTracker.ParseMessage(message) is { } kick)
            cutoffs.Apply(kick.UserId, kick.Cutoff);
        else
            logger.LogWarning("Ignored a malformed session cutoff message.");
    }

    public async Task ReloadAsync()
    {
        try
        {
            // First, so the hash read below already holds them (merged with what other servers wrote).
            tracker.ShareUnsharedCutoffs();

            var db = redis.GetDatabase();
            var stale = new List<HashEntry>();
            foreach (var entry in await db.HashGetAllAsync(RedisActiveUserSessionTracker.CutoffsKey))
            {
                var cutoff = RedisActiveUserSessionTracker.ParseValue(entry.Value.ToString());
                // A cutoff too far ahead of this server's clock is refused (and logged) by Apply but stays in the hash:
                // this clock may be the wrong one, and deleting it would cancel the kick on every server.
                if (cutoff is null || cutoffs.IsExpired(cutoff))
                    stale.Add(entry);
                else
                    cutoffs.Apply(entry.Name.ToString(), cutoff);
            }

            await DeleteIfUnchangedAsync(db, RedisActiveUserSessionTracker.CutoffsKey, stale);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            logger.LogWarning(ex, "Redis unavailable: session cutoffs not reloaded; the ones already known still apply.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Unexpected error while reloading session cutoffs; the next reload tries again.");
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        redis.ConnectionRestored -= OnConnectionRestored;
        if (_handler is not null)
            RedisSubscription.Forget(redis.GetSubscriber(), RedisActiveUserSessionTracker.CutoffChannel, _handler);
        await base.StopAsync(cancellationToken);
    }

    public override void Dispose()
    {
        _reloadNow.Dispose();
        base.Dispose();
    }
}

public sealed class RedisHealthCheck(IConnectionMultiplexer redis) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var latency = await redis.GetDatabase().PingAsync();
            return HealthCheckResult.Healthy($"{latency.TotalMilliseconds:0} ms");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Redis is unreachable.", ex);
        }
    }
}

public static class RedisScaleOut
{
    public const string InstanceName = "madarik:";

    /// <summary>
    /// One connection shared by everything that needs Redis. Created on first use, and it never aborts on a failed
    /// connect (the site starts while Redis is down and reconnects in the background). Commands fail fast while it is
    /// disconnected instead of queueing, so a Redis outage never stalls page requests.
    /// </summary>
    public static Lazy<IConnectionMultiplexer> CreateConnection(string connectionString)
        => new(() =>
        {
            var options = ConfigurationOptions.Parse(connectionString);
            options.AbortOnConnectFail = false;
            options.BacklogPolicy = BacklogPolicy.FailFast;
            options.ClientName ??= "madarik";
            // Every pub/sub channel (SignalR backplane, cache-tag eviction) is namespaced, so another app on the same Redis
            // never receives or sends this site's messages.
            options.ChannelPrefix = RedisChannel.Literal(InstanceName);
            return ConnectionMultiplexer.Connect(options);
        });

    /// <summary>
    /// Shared state for several servers: distributed cache (HybridCache L2, request throttles), session radar and
    /// session cutoffs (instant kicks), course-lounge membership, cache-tag eviction on every server, and a readiness check.
    /// The SignalR backplane and the output cache store are wired in WebUI with the same connection.
    /// </summary>
    public static IServiceCollection AddRedisSharedState(this IServiceCollection services, Lazy<IConnectionMultiplexer> connection)
    {
        services.AddSingleton(_ => connection.Value);

        // Add (not TryAdd): the last IDistributedCache wins over the in-memory one registered by AddInfrastructureServices.
        services.AddStackExchangeRedisCache(o =>
        {
            o.InstanceName = InstanceName;
            o.ConnectionMultiplexerFactory = () => Task.FromResult(connection.Value);
        });

        // The cutoff store is the state every request reads and the sync service fills (also registered by AddInfrastructureServices).
        services.AddSessionCutoffs();
        // One instance for both: the sync service retries the cutoffs this tracker could not share.
        services.AddSingleton<RedisActiveUserSessionTracker>();
        services.Replace(ServiceDescriptor.Singleton<IActiveUserSessionTracker>(sp => sp.GetRequiredService<RedisActiveUserSessionTracker>()));
        services.Replace(ServiceDescriptor.Singleton<ICourseChatConnections, RedisCourseChatConnections>());
        services.Replace(ServiceDescriptor.Singleton<ICacheTagBroadcaster, RedisCacheTagBroadcaster>());
        services.Replace(ServiceDescriptor.Singleton<IUsedOneTimeCodes, RedisUsedOneTimeCodes>());
        // Atomic on the shared store: a read-then-write throttle let requests on two servers take the same lock.
        services.Replace(ServiceDescriptor.Singleton<IRequestThrottle, RedisRequestThrottle>());
        services.Replace(ServiceDescriptor.Singleton<ISignInAttemptCounter, RedisSignInAttemptCounter>());
        services.AddHostedService<RedisCacheTagSubscriber>();
        services.AddHostedService<RedisSessionCutoffSync>();

        services.AddHealthChecks().AddCheck<RedisHealthCheck>("redis", tags: ["ready"]);
        return services;
    }
}
