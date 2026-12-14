using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Infrastructure.Caching;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// F11/F19 on Redis: the cache-based lock and sign-in counter read and then wrote, so two servers could both see "free".
/// Each server here is its own instance on one Redis; the reservation is atomic in Redis itself.
/// </summary>
public sealed class RedisLocksAndSeatsHoldAcrossServersTests
{
    private static readonly Lazy<IConnectionMultiplexer> Redis = new(() => RedisScaleOut.CreateConnection(RedisFactAttribute.Connection!).Value);

    private static RedisRequestThrottle Throttle() => new(Redis.Value, NullLogger<RedisRequestThrottle>.Instance);

    private static RedisSignInAttemptCounter Counter(TimeProvider clock)
        => new(Redis.Value, clock, TestEmailKeys.Instance, NullLogger<RedisSignInAttemptCounter>.Instance);

    [RedisFact]
    public async Task ParallelLocksFromTwoServers_OnlyOneHoldsIt_AndOnlyTheHolderReleasesIt()
    {
        var key = $"quiz-submit:{Guid.NewGuid():N}";
        var servers = new[] { Throttle(), Throttle() };

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => servers[i % 2].TryLockAsync(key, TimeSpan.FromSeconds(30))));

        var holder = Assert.Single(results, r => r.Acquired);
        await servers[1].ReleaseAsync(key, "someone-else");
        Assert.False((await servers[0].TryLockAsync(key, TimeSpan.FromSeconds(30))).Acquired);

        await servers[1].ReleaseAsync(key, holder.Holder);
        Assert.True((await servers[0].TryLockAsync(key, TimeSpan.FromSeconds(30))).Acquired);
    }

    [RedisFact]
    public async Task ASeatTakenOnOneServer_ReadsAsHeldOnTheOther_UntilItsWindowEnds()
    {
        var key = $"signin-network:{Guid.NewGuid():N}:9";
        var servers = new[] { Throttle(), Throttle() };
        Assert.False(await servers[1].IsHeldAsync(key));

        Assert.True((await servers[0].TryAcquireAsync(key, TimeSpan.FromMilliseconds(500))).Acquired);
        Assert.True(await servers[1].IsHeldAsync(key));
        Assert.False((await servers[1].TryAcquireAsync(key, TimeSpan.FromSeconds(30))).Acquired);   // the read did not free it

        await Task.Delay(TimeSpan.FromMilliseconds(800));   // Redis expires the key on its own clock
        Assert.False(await servers[1].IsHeldAsync(key));
    }

    [RedisFact]
    public async Task ParallelSignInsFromTwoServers_GetNoMoreSeatsThanTheLimit()
    {
        var clock = TestClock.New();
        var email = SignInAttemptKeys.Email($"race-{Guid.NewGuid():N}@academy.test");
        var servers = new[] { Counter(clock), Counter(clock) };

        var seats = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => servers[i % 2].TryReserveAsync(email)));

        Assert.Equal(ISignInAttemptCounter.MaxAttempts, seats.Count(s => s.Granted));
        Assert.True((await servers[0].GetAsync(email))?.IsLocked);
    }
}
