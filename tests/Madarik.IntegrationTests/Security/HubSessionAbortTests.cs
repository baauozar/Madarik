using System.Security.Claims;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Infrastructure.Caching;
using Madarik.Infrastructure.Realtime;
using Madarik.Infrastructure.Security;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// A cutoff used to stop only the next request or hub call. The notifications hub has no client methods, so its open
/// WebSocket kept receiving (an admin who lost the role kept getting admin broadcasts for up to 8 hours if the browser
/// ignored the SessionEnded message). Now every server aborts the matching connections when the cutoff reaches it.
/// </summary>
public sealed class HubSessionAbortTests
{
    private const string UserId = "student-1";

    private sealed class Connection(string connectionId, string? userId, DateTimeOffset? sessionStart) : HubCallerContext
    {
        public bool Aborted { get; private set; }
        public override string ConnectionId => connectionId;
        public override string? UserIdentifier => userId;
        public override ClaimsPrincipal? User { get; } = Principal(userId, sessionStart);
        public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();
        public override IFeatureCollection Features { get; } = new FeatureCollection();
        public override CancellationToken ConnectionAborted => CancellationToken.None;
        public override void Abort() => Aborted = true;
    }

    private static ClaimsPrincipal Principal(string? userId, DateTimeOffset? sessionStart)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            userId is null ? [] : [new Claim(ClaimTypes.NameIdentifier, userId)], "test"));
        if (sessionStart is { } start)
            SessionStartClaim.StampIfMissing(principal, start);
        return principal;
    }

    private sealed class ProbeHub : Hub;

    private sealed class NoServices : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    private static Task ConnectAsync(RevokedUserHubFilter filter, HubCallerContext connection)
        => filter.OnConnectedAsync(new HubLifetimeContext(connection, new NoServices(), new ProbeHub()), _ => Task.CompletedTask);

    private static Task DisconnectAsync(RevokedUserHubFilter filter, HubCallerContext connection)
        => filter.OnDisconnectedAsync(new HubLifetimeContext(connection, new NoServices(), new ProbeHub()), null, (_, _) => Task.CompletedTask);

    [Fact]
    public async Task KickedUsersOpenHubConnection_IsAbortedOnThisServer_OthersStay()
    {
        var clock = TestClock.New();
        var hubs = new HubSessionRegistry();
        var sessions = TestSessions.Tracker(clock, hubs);
        var filter = new RevokedUserHubFilter(sessions, hubs);
        var kicked = new Connection("tab-1", UserId, clock.GetUtcNow());
        var otherUser = new Connection("tab-2", "student-2", clock.GetUtcNow());
        await ConnectAsync(filter, kicked);
        await ConnectAsync(filter, otherUser);
        Assert.Equal(2, hubs.Count);

        clock.Advance(TimeSpan.FromMinutes(1));
        sessions.EndSessionsStartedBefore(UserId, clock.GetUtcNow(), SessionEndReason.Locked);

        Assert.True(kicked.Aborted);
        Assert.False(otherUser.Aborted);
        Assert.Equal(1, hubs.Count);
    }

    [Fact]
    public async Task ACutoffArrivingThroughRedis_AbortsTheConnectionOnThatServer()
    {
        await using var redis = await ConnectionMultiplexer.ConnectAsync("127.0.0.1:1,abortConnect=false,connectTimeout=200,syncTimeout=200,connectRetry=0");
        var clock = TestClock.New();
        var hubsOnServerB = new HubSessionRegistry();
        var storeOnServerB = TestSessions.Store(clock, hubsOnServerB);
        var trackerOnServerB = new RedisActiveUserSessionTracker(redis, storeOnServerB, clock, NullLogger<RedisActiveUserSessionTracker>.Instance);
        var filter = new RevokedUserHubFilter(trackerOnServerB, hubsOnServerB);
        var connection = new Connection("tab-on-b", UserId, clock.GetUtcNow());
        await ConnectAsync(filter, connection);
        clock.Advance(TimeSpan.FromMinutes(1));

        // What server A publishes when it locks the account, as server B's sync service receives it.
        var sync = new RedisSessionCutoffSync(redis, storeOnServerB, trackerOnServerB, NullLogger<RedisSessionCutoffSync>.Instance);
        sync.ApplyMessage(RedisActiveUserSessionTracker.FormatMessage(UserId, new SessionCutoff(clock.GetUtcNow(), SessionEndReason.RolesChanged)));

        Assert.True(connection.Aborted);
        Assert.Equal(0, hubsOnServerB.Count);
    }

    [Fact]
    public async Task TheKeptSession_IsAbortedOnHubsToo_SoACopyOfItsCookieCannotStayConnected()
    {
        var clock = TestClock.New();
        var hubs = new HubSessionRegistry();
        var sessions = TestSessions.Tracker(clock, hubs);
        var filter = new RevokedUserHubFilter(sessions, hubs);
        var thisDevice = new Connection("this-device", UserId, clock.GetUtcNow());
        var copiedCookie = new Connection("copied-cookie", UserId, clock.GetUtcNow());
        clock.Advance(TimeSpan.FromSeconds(5));
        var otherDevice = new Connection("other-device", UserId, clock.GetUtcNow());
        await ConnectAsync(filter, thisDevice);
        await ConnectAsync(filter, copiedCookie);
        await ConnectAsync(filter, otherDevice);
        clock.Advance(TimeSpan.FromMinutes(1));

        sessions.EndSessionsStartedBefore(UserId, clock.GetUtcNow(), SessionEndReason.SignedOutEverywhere, keepSessionStartedAt: TestClock.Start);

        Assert.True(thisDevice.Aborted);
        Assert.True(copiedCookie.Aborted);
        Assert.True(otherDevice.Aborted);
        Assert.Equal(0, hubs.Count);

        // The kept session's page requests still pass, but a new connection from it is refused at connect.
        Assert.False(sessions.GetCutoff(UserId)!.Ends(TestClock.Start));
        var reconnect = new Connection("reconnect", UserId, TestClock.Start);
        await ConnectAsync(filter, reconnect);
        Assert.True(reconnect.Aborted);
        Assert.Equal(0, hubs.Count);

        // The new cookie the device received starts after the cutoff and connects.
        var newCookie = new Connection("new-cookie", UserId, clock.GetUtcNow());
        await ConnectAsync(filter, newCookie);
        Assert.False(newCookie.Aborted);
    }

    [Fact]
    public async Task ALegacyKeptSession_KeepsItsPageRequests_ButNotItsHubConnection()
    {
        var clock = TestClock.New();
        var hubs = new HubSessionRegistry();
        var sessions = TestSessions.Tracker(clock, hubs);
        var legacy = new Connection("legacy", UserId, sessionStart: null);
        await ConnectAsync(new RevokedUserHubFilter(sessions, hubs), legacy);
        clock.Advance(TimeSpan.FromMinutes(1));

        sessions.EndSessionsStartedBefore(UserId, clock.GetUtcNow(), SessionEndReason.SignedOutEverywhere, SessionCutoff.LegacySessionStart);

        var cutoff = sessions.GetCutoff(UserId)!;
        Assert.False(cutoff.Ends(null));
        Assert.True(cutoff.Ends(TestClock.Start));
        Assert.True(legacy.Aborted);
    }

    // ─── merging cutoffs ───

    [Fact]
    public void AKeepCutoff_DoesNotReviveASessionEndedByAnEarlierKick()
    {
        var clock = TestClock.New();
        var store = TestSessions.Store(clock);
        var stolenSession = clock.GetUtcNow();
        clock.Advance(TimeSpan.FromMinutes(1));
        store.Apply(UserId, new SessionCutoff(clock.GetUtcNow(), SessionEndReason.Locked));
        clock.Advance(TimeSpan.FromMinutes(1));

        // The ended session asks to end the others (it reached a server that had not heard of the kick yet).
        store.Apply(UserId, new SessionCutoff(clock.GetUtcNow(), SessionEndReason.SignedOutEverywhere, stolenSession));

        var merged = store.Get(UserId)!;
        Assert.Equal(clock.GetUtcNow(), merged.CutoffUtc);
        Assert.Null(merged.KeepSessionStartedAt);
        Assert.True(merged.Ends(stolenSession));
    }

    [Fact]
    public void AnEarlierKickArrivingLate_StillEndsTheKeptSession()
    {
        var clock = TestClock.New();
        var store = TestSessions.Store(clock);
        var session = clock.GetUtcNow();
        clock.Advance(TimeSpan.FromMinutes(2));
        var keepCutoff = new SessionCutoff(clock.GetUtcNow(), SessionEndReason.SignedOutEverywhere, session);
        store.Apply(UserId, keepCutoff);

        store.Apply(UserId, new SessionCutoff(clock.GetUtcNow().AddMinutes(-1), SessionEndReason.Locked));

        Assert.Equal(keepCutoff with { KeepSessionStartedAt = null }, store.Get(UserId));
    }

    [Fact]
    public void AKeepCutoff_KeepsASessionThatStartedAfterTheEarlierKick()
    {
        var clock = TestClock.New();
        var store = TestSessions.Store(clock);
        store.Apply(UserId, new SessionCutoff(clock.GetUtcNow(), SessionEndReason.RolesChanged));
        clock.Advance(TimeSpan.FromMinutes(1));
        var newSession = clock.GetUtcNow();
        clock.Advance(TimeSpan.FromMinutes(1));
        var keepCutoff = new SessionCutoff(clock.GetUtcNow(), SessionEndReason.SignedOutEverywhere, newSession);

        store.Apply(UserId, keepCutoff);

        Assert.Equal(keepCutoff, store.Get(UserId));
        Assert.False(store.Get(UserId)!.Ends(newSession));
    }

    [Fact]
    public async Task AClosedConnection_LeavesTheRegistry()
    {
        var hubs = new HubSessionRegistry();
        var filter = new RevokedUserHubFilter(TestSessions.Tracker(TestClock.New(), hubs), hubs);
        var connection = new Connection("tab-1", UserId, TestClock.Start);

        await ConnectAsync(filter, connection);
        await DisconnectAsync(filter, connection);

        Assert.Equal(0, hubs.Count);
    }

    [Fact]
    public async Task AConnectionRefusedAtConnect_IsNotKept()
    {
        var clock = TestClock.New();
        var hubs = new HubSessionRegistry();
        var sessions = TestSessions.Tracker(clock, hubs);
        var connection = new Connection("tab-1", UserId, clock.GetUtcNow());
        clock.Advance(TimeSpan.FromMinutes(1));
        sessions.EndSessionsStartedBefore(UserId, clock.GetUtcNow(), SessionEndReason.Deleted);

        await ConnectAsync(new RevokedUserHubFilter(sessions, hubs), connection);

        Assert.True(connection.Aborted);
        Assert.Equal(0, hubs.Count);
    }

    [Fact]
    public void ACutoffAlreadyKnown_ReloadedAgain_DoesNotAbortAgain()
    {
        var clock = TestClock.New();
        var hubs = new HubSessionRegistry();
        var store = TestSessions.Store(clock, hubs);
        var cutoff = new SessionCutoff(clock.GetUtcNow(), SessionEndReason.Locked);
        store.Apply(UserId, cutoff);

        // A legacy connection without a start time is ended by any cutoff; only a cutoff that is new here aborts it.
        var legacy = new Connection("legacy", UserId, sessionStart: null);
        hubs.Add(legacy);
        store.Apply(UserId, cutoff with { });

        Assert.False(legacy.Aborted);
    }

    // ─── future-dated cutoffs ───

    [Fact]
    public void ACutoffFarInTheFuture_IsRefused_AndLogged()
    {
        var clock = TestClock.New();
        var logger = new RecordingLogger<SessionCutoffStore>();
        var store = TestSessions.Store(clock, logger: logger);

        Assert.False(store.Apply(UserId, new SessionCutoff(clock.GetUtcNow().AddMinutes(3), SessionEndReason.Locked)));
        Assert.Null(store.Get(UserId));
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains(UserId));

        // A small clock difference between servers is accepted.
        Assert.True(store.Apply(UserId, new SessionCutoff(clock.GetUtcNow().Add(SessionCutoffStore.FutureTolerance), SessionEndReason.Locked)));
    }

    [Fact]
    public async Task AFutureDatedCutoffFromRedis_IsIgnored()
    {
        await using var redis = await ConnectionMultiplexer.ConnectAsync("127.0.0.1:1,abortConnect=false,connectTimeout=200,syncTimeout=200,connectRetry=0");
        var clock = TestClock.New();
        var store = TestSessions.Store(clock);
        var tracker = new RedisActiveUserSessionTracker(redis, store, clock, NullLogger<RedisActiveUserSessionTracker>.Instance);
        var sync = new RedisSessionCutoffSync(redis, store, tracker, NullLogger<RedisSessionCutoffSync>.Instance);

        sync.ApplyMessage(RedisActiveUserSessionTracker.FormatMessage(UserId, new SessionCutoff(clock.GetUtcNow().AddDays(1), SessionEndReason.Locked)));

        Assert.Null(store.Get(UserId));
        Assert.True(store.IsTooFarAhead(new SessionCutoff(clock.GetUtcNow().AddDays(1), SessionEndReason.Locked)));
    }

    [Fact]
    public void ExpiredCutoffs_ArePrunedAtMostOncePerMinute()
    {
        var clock = TestClock.New();
        var store = TestSessions.Store(clock);
        store.Apply("u1", new SessionCutoff(clock.GetUtcNow(), SessionEndReason.Locked));

        clock.Advance(SessionCutoffStore.EntryLifetime + TimeSpan.FromMinutes(1));
        store.Apply("u2", new SessionCutoff(clock.GetUtcNow(), SessionEndReason.Locked));
        Assert.Equal(1, store.Count);   // u1 expired and a minute had passed: pruned

        store.Apply("u3", new SessionCutoff(clock.GetUtcNow() - SessionCutoffStore.EntryLifetime + TimeSpan.FromSeconds(10), SessionEndReason.Locked));
        clock.Advance(TimeSpan.FromSeconds(20));   // u3 is now expired
        store.Apply("u4", new SessionCutoff(clock.GetUtcNow(), SessionEndReason.Locked));
        Assert.Equal(3, store.Count);   // less than a minute since the last prune: no scan

        clock.Advance(SessionCutoffStore.PruneInterval);
        store.Apply("u5", new SessionCutoff(clock.GetUtcNow(), SessionEndReason.Locked));
        Assert.Equal(3, store.Count);   // u3 pruned; u2, u4, u5 stay
    }

    // ─── Redis message format ───

    [Fact]
    public void TheKeptSession_TravelsThroughRedis()
    {
        var cutoff = new SessionCutoff(TestClock.Start, SessionEndReason.SignedOutEverywhere, TestClock.Start.AddMinutes(-30));

        var parsed = RedisActiveUserSessionTracker.ParseMessage(RedisActiveUserSessionTracker.FormatMessage(UserId, cutoff));

        Assert.Equal((UserId, cutoff), parsed);
        Assert.Equal(new SessionCutoff(TestClock.Start, SessionEndReason.Locked),
            RedisActiveUserSessionTracker.ParseValue(TestClock.Start.UtcTicks + "|Locked"));
        Assert.Null(RedisActiveUserSessionTracker.ParseValue(TestClock.Start.UtcTicks + "|Locked|x"));
        Assert.Null(RedisActiveUserSessionTracker.ParseValue(TestClock.Start.UtcTicks + "|Locked|1|2"));
    }
}
