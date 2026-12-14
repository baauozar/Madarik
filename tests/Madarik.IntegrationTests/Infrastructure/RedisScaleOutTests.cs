using Madarik.Application.Common.Interfaces;
using Madarik.Infrastructure.Caching;
using Madarik.Infrastructure.Hubs;
using Madarik.Infrastructure.Security;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Extensions;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>Runs only against a real Redis: set REDIS_TEST_CONNECTION (CI does, with a Redis service container).</summary>
public sealed class RedisFactAttribute : FactAttribute
{
    public static string? Connection => Environment.GetEnvironmentVariable("REDIS_TEST_CONNECTION");

    public RedisFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Connection))
            Skip = "REDIS_TEST_CONNECTION is not set.";
    }
}

/// <summary>
/// Two "servers" (two separate service instances on one Redis) must agree on who is kicked out, who is in a lounge,
/// and which cached data is stale.
/// </summary>
public sealed class RedisScaleOutTests
{
    private static readonly Lazy<IConnectionMultiplexer> Redis = new(() => RedisScaleOut.CreateConnection(RedisFactAttribute.Connection!).Value);

    private static RedisActiveUserSessionTracker Tracker(TimeProvider clock)
        => new(Redis.Value, TestSessions.Store(clock), clock, NullLogger<RedisActiveUserSessionTracker>.Instance);

    private static string NewUserId() => Guid.NewGuid().ToString();

    [RedisFact]
    public void TheSessionRadar_ShowsActivityFromEveryServer_AndPersonalDataExpires()
    {
        var serverA = Tracker(TimeProvider.System);
        var serverB = Tracker(TimeProvider.System);
        var userId = NewUserId();

        serverA.RecordActivity(userId, "radar@example.com", "Instructor", "10.0.0.2", "/instructor",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");

        var session = Assert.Single(serverB.GetActiveSessions(), s => s.UserId == userId);
        Assert.Equal("radar@example.com", session.UserEmail);
        Assert.Equal("/instructor", session.LastPath);
        Assert.Equal("Chrome · Windows", session.UserAgentShort);   // the summary travels, never the raw header

        var ttl = Redis.Value.GetDatabase().KeyTimeToLive($"madarik:sessions:user:{userId}");
        Assert.NotNull(ttl);
        Assert.InRange(ttl.Value, TimeSpan.FromMinutes(59), TimeSpan.FromMinutes(60));
    }

    [RedisFact]
    public async Task LoungeMembership_IsSharedAcrossServers_AndADisconnectCleansItUp()
    {
        var serverA = new RedisCourseChatConnections(Redis.Value);
        var serverB = new RedisCourseChatConnections(Redis.Value);
        var userId = NewUserId();
        var course1 = Guid.NewGuid();
        var course2 = Guid.NewGuid();

        await serverA.AddAsync("conn-a", course1, userId);
        await serverA.AddAsync("conn-a", course2, userId);
        await serverB.AddAsync("conn-b", course1, userId);

        Assert.Equal(["conn-a", "conn-b"], (await serverA.ConnectionsOfAsync(userId, course1)).Order());
        Assert.Equal(3, (await serverB.MembershipsOfAsync(userId)).Count);   // a lock reaches every lounge on every server

        await serverB.RemoveConnectionAsync("conn-a");   // the socket closed; the other server cleans up
        Assert.Equal(["conn-b"], await serverA.ConnectionsOfAsync(userId, course1));
        Assert.Empty(await serverA.ConnectionsOfAsync(userId, course2));
        Assert.Equal([("conn-b", course1)], await serverA.MembershipsOfAsync(userId));

        await serverA.RemoveAsync("conn-b", course1, userId);
        Assert.Empty(await serverB.ConnectionsOfAsync(userId, course1));
        Assert.Empty(await serverB.MembershipsOfAsync(userId));
    }

    [RedisFact]
    public async Task TheCompareAndDeleteScript_RemovesOnlyEntriesStillHoldingTheValueRead()
    {
        // FakeRedis stands in for this script elsewhere; here the real Lua runs.
        var db = Redis.Value.GetDatabase();
        RedisKey hash = "madarik:test:cutoffs:" + Guid.NewGuid();
        await db.HashSetAsync(hash, [new HashEntry("stale", "1|Locked"), new HashEntry("rewritten", "2|Locked"), new HashEntry("other", "3|Locked")]);
        await db.HashSetAsync(hash, "rewritten", "9|Locked");   // another server's fresh kick after the read

        var removed = await RedisSessionCutoffSync.DeleteIfUnchangedAsync(db, hash,
            [new HashEntry("stale", "1|Locked"), new HashEntry("rewritten", "2|Locked"), new HashEntry("missing", "4|Locked")]);

        Assert.Equal(1, removed);
        Assert.False(await db.HashExistsAsync(hash, "stale"));
        Assert.Equal("9|Locked", (string?)await db.HashGetAsync(hash, "rewritten"));
        Assert.Equal("3|Locked", (string?)await db.HashGetAsync(hash, "other"));
        await db.KeyDeleteAsync(hash);
    }

    /// <summary>
    /// A server owns its connection, as in production: the provider disposes it with the server. Sharing the static
    /// connection here let the first disposed server close it for every later test.
    /// </summary>
    private static ServiceProvider Server()
    {
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(TimeProvider.System);
        services.AddHybridCache();
        services.AddRedisSharedState(RedisScaleOut.CreateConnection(RedisFactAttribute.Connection!));
        return services.BuildServiceProvider();
    }

    private static async Task<List<IHostedService>> StartHostedAsync(IServiceProvider server)
    {
        var hosted = server.GetServices<IHostedService>().ToList();
        foreach (var service in hosted)
            await service.StartAsync(default);
        return hosted;
    }

    private static async Task StopHostedAsync(List<IHostedService> hosted)
    {
        foreach (var service in hosted)
            await service.StopAsync(default);
    }

    /// <summary>Subscriptions are made in the background so the site never waits on Redis at start.</summary>
    private static async Task WaitForSubscriptionAsync(IServiceProvider server, RedisChannel channel)
    {
        var subscriber = server.GetRequiredService<IConnectionMultiplexer>().GetSubscriber();
        for (var i = 0; i < 100 && subscriber.SubscribedEndpoint(channel) is null; i++)
            await Task.Delay(50);
        Assert.NotNull(subscriber.SubscribedEndpoint(channel));
    }

    private static async Task<SessionCutoff?> WaitForCutoffAsync(IActiveUserSessionTracker tracker, string userId)
    {
        for (var i = 0; i < 100 && tracker.GetCutoff(userId) is null; i++)
            await Task.Delay(50);
        return tracker.GetCutoff(userId);
    }

    [RedisFact]
    public async Task Cutoff_ReachesAnotherServerThroughRedis()
    {
        await using var serverA = Server();
        await using var serverB = Server();
        var hostedB = await StartHostedAsync(serverB);
        await WaitForSubscriptionAsync(serverB, RedisActiveUserSessionTracker.CutoffChannel);
        var userId = NewUserId();
        var trackerA = serverA.GetRequiredService<IActiveUserSessionTracker>();
        var trackerB = serverB.GetRequiredService<IActiveUserSessionTracker>();
        var cutoff = new SessionCutoff(new DateTimeOffset(TimeProvider.System.GetUtcNow().UtcTicks, TimeSpan.Zero), SessionEndReason.Locked);

        trackerA.RecordActivity(userId, "s@example.com", "Student", "10.0.0.1", "/student", "UA");
        trackerA.EndSessionsStartedBefore(userId, cutoff.CutoffUtc, cutoff.Reason);

        Assert.Equal(cutoff, trackerA.GetCutoff(userId));   // applied locally first
        Assert.Equal(cutoff, await WaitForCutoffAsync(trackerB, userId.ToUpperInvariant()));
        Assert.DoesNotContain(trackerB.GetActiveSessions(), s => s.UserId == userId);
        await StopHostedAsync(hostedB);
    }

    [RedisFact]
    public async Task AServerStartedAfterAKick_LoadsItFromRedis()
    {
        await using var serverA = Server();
        var userId = NewUserId();
        var now = TimeProvider.System.GetUtcNow();
        serverA.GetRequiredService<IActiveUserSessionTracker>().EndSessionsStartedBefore(userId, now, SessionEndReason.RolesChanged);   // the hash write is awaited

        await using var serverB = Server();
        var hostedB = await StartHostedAsync(serverB);

        var loaded = await WaitForCutoffAsync(serverB.GetRequiredService<IActiveUserSessionTracker>(), userId);
        Assert.Equal(SessionEndReason.RolesChanged, loaded?.Reason);
        Assert.Equal(now.UtcTicks, loaded?.CutoffUtc.UtcTicks);
        await StopHostedAsync(hostedB);
    }

    [RedisFact]
    public async Task EvictingATag_ClearsTheLocalCopyOnEveryServer()
    {
        await using var serverA = Server();
        await using var serverB = Server();
        var hostedB = await StartHostedAsync(serverB);
        await WaitForSubscriptionAsync(serverB, RedisCacheTagBroadcaster.Channel);

        var key = "test:" + Guid.NewGuid();
        var tag = "tag-" + Guid.NewGuid();
        var cacheB = serverB.GetRequiredService<HybridCache>();
        Assert.Equal("old", await cacheB.GetOrCreateAsync(key, _ => ValueTask.FromResult("old"), tags: [tag]));
        await Task.Delay(100);   // HybridCache compares coarse timestamps: an eviction in the same tick as the write is ignored

        // Server A changes the data and evicts the tag (HybridAwareOutputCacheStore does both steps).
        await serverA.GetRequiredService<HybridCache>().RemoveByTagAsync(tag);
        await serverA.GetRequiredService<ICacheTagBroadcaster>().PublishAsync(tag, default);

        string? seen = null;
        for (var i = 0; i < 50 && seen != "new"; i++)
        {
            await Task.Delay(50);
            seen = await cacheB.GetOrCreateAsync(key, _ => ValueTask.FromResult("new"), tags: [tag]);
        }
        Assert.Equal("new", seen);
        await StopHostedAsync(hostedB);
    }

    [Fact]
    public void WhenRedisIsDown_TheKickCheckFailsOpen_InsteadOfBreakingEveryPage()
    {
        var down = RedisScaleOut.CreateConnection("127.0.0.1:1,connectTimeout=200").Value;
        var tracker = new RedisActiveUserSessionTracker(down, TestSessions.Store(TimeProvider.System), TimeProvider.System, NullLogger<RedisActiveUserSessionTracker>.Instance);

        Assert.Null(tracker.GetCutoff("u1"));
        tracker.RecordActivity("u1", "e@example.com", "Student", "ip", "/", "UA");   // no throw
    }

    [Fact]
    public void WithARedisConnectionString_SharedStateMovesToRedis_AndOutputCacheUsesTheRedisStore()
    {
        var services = new ServiceCollection().AddLogging().AddSingleton(TimeProvider.System);
        services.AddDistributedMemoryCache();   // what AddInfrastructureServices registers first
        services.AddHybridCache();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Redis"] = "127.0.0.1:1" })
            .Build();

        services.AddCloudScaleReadiness(config);
        services.AddOutputCache();   // Program.cs order: after AddCloudScaleReadiness

        Assert.Contains("Redis", services.Last(d => d.ServiceType == typeof(IDistributedCache)).ImplementationType?.Name ?? "");
        Assert.Contains("Redis", services.Last(d => d.ServiceType == typeof(IOutputCacheStore)).ImplementationType?.Name ?? "");
        Assert.Equal(ServiceLifetime.Singleton, services.Single(d => d.ServiceType == typeof(RedisActiveUserSessionTracker)).Lifetime);
        Assert.Equal(ServiceLifetime.Singleton, services.Last(d => d.ServiceType == typeof(IActiveUserSessionTracker)).Lifetime);
        Assert.Equal(ServiceLifetime.Singleton, services.Single(d => d.ServiceType == typeof(SessionCutoffStore)).Lifetime);
        Assert.Contains(services, d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(RedisSessionCutoffSync));
        Assert.Equal(typeof(RedisCourseChatConnections), services.Last(d => d.ServiceType == typeof(ICourseChatConnections)).ImplementationType);
        Assert.Equal(typeof(RedisCacheTagBroadcaster), services.Last(d => d.ServiceType == typeof(ICacheTagBroadcaster)).ImplementationType);
    }

    [Fact]
    public void TheSessionTracker_AndTheCutoffSync_ShareOneTrackerInstance()
    {
        // The sync's reload retries the cutoffs the tracker could not share: it must be the tracker the requests use.
        var services = new ServiceCollection().AddLogging().AddSingleton(TimeProvider.System);
        services.AddDistributedMemoryCache();
        services.AddHybridCache();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Redis"] = "127.0.0.1:1,connectTimeout=200,connectRetry=0" })
            .Build();
        services.AddCloudScaleReadiness(config);
        using var provider = services.BuildServiceProvider();

        Assert.Same(provider.GetRequiredService<RedisActiveUserSessionTracker>(), provider.GetRequiredService<IActiveUserSessionTracker>());
    }
}
