using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Infrastructure.Caching;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// Two races the scan found. A lock that outlived its window could be released by the request that had lost it, freeing
/// the next holder's lock; and the sign-in counter read the count, tested the password, then wrote, so parallel guesses
/// all saw the same count and tested far more passwords than the limit.
/// </summary>
public sealed class LocksAndSignInSeatsHoldUnderRacesTests
{
    private static IDistributedCache NewCache() => new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));

    private static DistributedRequestThrottle NewThrottle(TimeProvider clock)
        => new(NewCache(), clock, NullLogger<DistributedRequestThrottle>.Instance);

    [Fact]
    public async Task ALockWhoseWindowEnded_IsNotReleasedByItsFormerHolder()
    {
        var clock = TestClock.New();
        var throttle = NewThrottle(clock);
        var first = await throttle.TryLockAsync("checkout:1", TimeSpan.FromSeconds(30));
        Assert.True(first.Acquired);

        clock.Advance(TimeSpan.FromSeconds(31));   // the first request is still saving when its lock runs out
        var second = await throttle.TryLockAsync("checkout:1", TimeSpan.FromSeconds(30));
        Assert.True(second.Acquired);

        await throttle.ReleaseAsync("checkout:1", first.Holder, CancellationToken.None);   // the first one finishes late

        Assert.False((await throttle.TryLockAsync("checkout:1", TimeSpan.FromSeconds(30))).Acquired);
        await throttle.ReleaseAsync("checkout:1", second.Holder, CancellationToken.None);
        Assert.True((await throttle.TryLockAsync("checkout:1", TimeSpan.FromSeconds(30))).Acquired);
    }

    /// <summary>A lock refuses when its store cannot be reached: two saves at once are worse than one retry.</summary>
    [Fact]
    public async Task ALock_FailsClosed_WhileANuisanceLimit_FailsOpen()
    {
        var throttle = new DistributedRequestThrottle(new UnreachableCache(), TestClock.New(), NullLogger<DistributedRequestThrottle>.Instance);

        Assert.False((await throttle.TryLockAsync("quiz:1", TimeSpan.FromSeconds(10))).Acquired);
        Assert.True((await throttle.TryAcquireAsync("mail:1", TimeSpan.FromSeconds(10))).Acquired);
    }

    [Fact]
    public async Task ParallelSignInAttempts_GetNoMoreSeatsThanTheLimit()
    {
        var counter = SignInAttemptsFor.New(TestClock.New());

        var seats = await Task.WhenAll(Enumerable.Range(0, 40).Select(_ => Task.Run(() => counter.TryReserveAsync(SignInAttemptKeys.Email("target@academy.test")))));

        Assert.Equal(ISignInAttemptCounter.MaxAttempts, seats.Count(s => s.Granted));
        Assert.True((await counter.GetAsync(SignInAttemptKeys.Email("target@academy.test")))!.Value.IsLocked);
    }

    [Fact]
    public async Task AReleasedSeat_LiftsThePauseItStarted()
    {
        var counter = SignInAttemptsFor.New(TestClock.New());
        for (var i = 0; i < ISignInAttemptCounter.MaxAttempts; i++)
            Assert.True((await counter.TryReserveAsync(SignInAttemptKeys.Email("user@academy.test"))).Granted);
        Assert.False((await counter.TryReserveAsync(SignInAttemptKeys.Email("user@academy.test"))).Granted);

        // The last seat turned out to be the right password of an account that still needs its second factor.
        await counter.ReleaseReservationAsync(SignInAttemptKeys.Email("user@academy.test"));

        Assert.True((await counter.TryReserveAsync(SignInAttemptKeys.Email("user@academy.test"))).Granted);
    }

    [Fact]
    public async Task IsHeld_IsTrueWhileTheSeatIsTaken_WithoutTakingIt()
    {
        var throttle = NewThrottle(TestClock.New());
        Assert.False(await throttle.IsHeldAsync("seat:1"));
        Assert.True((await throttle.TryAcquireAsync("seat:1", TimeSpan.FromMinutes(1))).Acquired);   // reading took nothing

        Assert.True(await throttle.IsHeldAsync("seat:1"));
        Assert.False(await throttle.IsHeldAsync("seat:2"));
    }

    [Fact]
    public async Task IsHeld_IsFalseOnceTheWindowEnded()
    {
        var clock = TestClock.New();
        var throttle = NewThrottle(clock);
        await throttle.TryAcquireAsync("seat:1", TimeSpan.FromMinutes(1));

        clock.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(1));

        Assert.False(await throttle.IsHeldAsync("seat:1"));
    }

    [Fact]
    public async Task IsHeld_ReadsAsFree_WhileTheStoreIsDown()
    {
        var throttle = new DistributedRequestThrottle(new UnreachableCache(), TestClock.New(), NullLogger<DistributedRequestThrottle>.Instance);

        Assert.False(await throttle.IsHeldAsync("seat:1"));
    }
}
