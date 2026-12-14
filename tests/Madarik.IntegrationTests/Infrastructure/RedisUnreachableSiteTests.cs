using System.Net;
using Madarik.Application.Common.Interfaces;
using Madarik.Infrastructure.Caching;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// The whole site with ConnectionStrings:Redis pointing at a port where nothing listens. Before the fix the host
/// refused to start (the cache-tag subscriber awaited SUBSCRIBE at start, which fails fast while disconnected).
/// Expected degraded behaviour: pages 200, hubs unavailable until Redis returns, /health/ready reports redis Unhealthy.
/// The database is EF InMemory: nothing here is about SQL.
/// </summary>
public sealed class RedisUnreachableSiteTests(RedisUnreachableSiteTests.Site site) : IClassFixture<RedisUnreachableSiteTests.Site>
{
    public sealed class Site : TestSite
    {
        // Database jobs are not under test (they need SQL Server); every Redis hosted service stays.
        protected override bool KeepsNonDatabaseJobs => true;

        protected override void ConfigureSettings(IWebHostBuilder builder)
            => builder.UseSetting("ConnectionStrings:Redis", "127.0.0.1:1,connectTimeout=300,syncTimeout=300");
    }

    [Fact]
    public async Task Site_Starts_WhenRedisIsConfiguredButUnreachable()
    {
        using var client = site.Visitor();

        var live = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        // Redis really is configured: the shared-state services are the Redis ones.
        Assert.IsType<RedisActiveUserSessionTracker>(site.Services.GetRequiredService<IActiveUserSessionTracker>());
        Assert.False(site.Services.GetRequiredService<IConnectionMultiplexer>().IsConnected);
    }

    [Fact]
    public async Task PublicPage_Returns200_WhenOutputCacheStoreFails()
    {
        using var client = site.Visitor();

        // Twice: the first visit tries to store the page, the second tries to read it; both hit the dead Redis store.
        var first = await client.GetAsync("/privacy");
        var second = await client.GetAsync("/privacy");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
    }

    [Fact]
    public async Task ReadyCheck_ReportsRedisUnhealthy()
    {
        using var client = site.Visitor();

        var report = await site.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync(r => r.Name == "redis");
        var ready = await client.GetAsync("/health/ready");

        Assert.Equal(HealthStatus.Unhealthy, report.Entries["redis"].Status);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
    }

    // ─── the store decorator on its own ───

    private sealed class BrokenStore : IOutputCacheStore
    {
        public ValueTask EvictByTagAsync(string tag, CancellationToken cancellationToken) => throw new RedisConnectionException(ConnectionFailureType.UnableToConnect, "down");
        public ValueTask<byte[]?> GetAsync(string key, CancellationToken cancellationToken) => throw new RedisTimeoutException("timeout", CommandStatus.Unknown);
        public ValueTask SetAsync(string key, byte[] value, string[]? tags, TimeSpan validFor, CancellationToken cancellationToken) => throw new RedisConnectionException(ConnectionFailureType.UnableToConnect, "down");
    }

    private sealed class BrokenBroadcaster : ICacheTagBroadcaster
    {
        public Task PublishAsync(string tag, CancellationToken ct) => Task.FromException(new RedisConnectionException(ConnectionFailureType.UnableToConnect, "down"));
    }

    [Fact]
    public async Task OutputCacheStoreFailures_AreAMiss_OrLogged_NeverAnError()
    {
        var services = new ServiceCollection();
        services.AddHybridCache();
        await using var provider = services.BuildServiceProvider();
        var hybrid = provider.GetRequiredService<HybridCache>();
        var store = new HybridAwareOutputCacheStore(new BrokenStore(), hybrid, new BrokenBroadcaster(), Madarik.IntegrationTests.TestDoubles.TestClock.New(), NullLogger<HybridAwareOutputCacheStore>.Instance);
        await hybrid.GetOrCreateAsync("k", _ => ValueTask.FromResult("old"), tags: ["public"]);
        await Task.Delay(100);   // HybridCache ignores an eviction in the same coarse tick as the write

        Assert.Null(await store.GetAsync("page", default));
        await store.SetAsync("page", [1], ["public"], TimeSpan.FromMinutes(1), default);
        await store.EvictByTagAsync("public", default);

        // The local data cache is still cleared although the output store and the broadcast failed.
        Assert.Equal("new", await hybrid.GetOrCreateAsync("k", _ => ValueTask.FromResult("new"), tags: ["public"]));
    }

    private sealed class CountingBrokenStore : IOutputCacheStore
    {
        public int Calls;
        public ValueTask EvictByTagAsync(string tag, CancellationToken cancellationToken) { Calls++; throw new RedisConnectionException(ConnectionFailureType.UnableToConnect, "down"); }
        public ValueTask<byte[]?> GetAsync(string key, CancellationToken cancellationToken) { Calls++; throw new RedisConnectionException(ConnectionFailureType.UnableToConnect, "down"); }
        public ValueTask SetAsync(string key, byte[] value, string[]? tags, TimeSpan validFor, CancellationToken cancellationToken) { Calls++; throw new RedisConnectionException(ConnectionFailureType.UnableToConnect, "down"); }
    }

    [Fact]
    public async Task AnOutage_SkipsTheStoreBriefly_AndLogsOncePerSkipWindow()
    {
        var services = new ServiceCollection();
        services.AddHybridCache();
        await using var provider = services.BuildServiceProvider();
        var clock = Madarik.IntegrationTests.TestDoubles.TestClock.New();
        var logger = new Madarik.IntegrationTests.TestDoubles.RecordingLogger<HybridAwareOutputCacheStore>();
        var inner = new CountingBrokenStore();
        var store = new HybridAwareOutputCacheStore(inner, provider.GetRequiredService<HybridCache>(), new BrokenBroadcaster(), clock, logger);

        // 100 page views within the skip window: one call to the dead store, one log entry with the exception.
        for (var i = 0; i < 100; i++)
        {
            Assert.Null(await store.GetAsync("page", default));
            await store.SetAsync("page", [1], ["public"], TimeSpan.FromMinutes(1), default);
        }
        Assert.Equal(1, inner.Calls);
        Assert.NotNull(Assert.Single(logger.Entries).Exception);

        // After each window the store is tried once again; each failure opens a new window and is logged once.
        for (var i = 0; i < 6; i++)
        {
            clock.Advance(HybridAwareOutputCacheStore.SkipAfterFailure + TimeSpan.FromSeconds(1));
            await store.GetAsync("page", default);
            await store.SetAsync("page", [1], ["public"], TimeSpan.FromMinutes(1), default);
        }
        Assert.Equal(7, inner.Calls);
        Assert.Equal(7, logger.Entries.Count);

        // An eviction inside the window still tries the store but logs nothing more.
        await store.EvictByTagAsync("public", default);
        Assert.Equal(8, inner.Calls);
        Assert.Equal(7, logger.Entries.Count);
    }

    [Fact]
    public async Task Evictions_AlwaysTryTheStore_EvenRightAfterAFailure()
    {
        var services = new ServiceCollection();
        services.AddHybridCache();
        await using var provider = services.BuildServiceProvider();
        var inner = new CountingBrokenStore();
        var store = new HybridAwareOutputCacheStore(inner, provider.GetRequiredService<HybridCache>(), new BrokenBroadcaster(),
            Madarik.IntegrationTests.TestDoubles.TestClock.New(), NullLogger<HybridAwareOutputCacheStore>.Instance);

        await store.GetAsync("page", default);
        await store.EvictByTagAsync("public", default);

        Assert.Equal(2, inner.Calls);
    }
}
