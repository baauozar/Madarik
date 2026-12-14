using System.Security.Claims;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Admin;
using Madarik.Domain.Constants;
using Madarik.Infrastructure.Hubs;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Realtime;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// Locking an account used to stop only the next request: an open WebSocket kept receiving notices and lounge messages until the tab was closed.
/// </summary>
public sealed class LiveSessionEndingTests
{
    private const string AdminId = "admin-1";
    private const string TargetId = "student-1";

    // ─── Locking the account ───

    private static TestUser Admin() => new(AdminId, AppRoles.Admin) { Email = "admin@test", DisplayName = "Admin" };

    private static AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"LiveEnd_{Guid.NewGuid():N}").Options);

    /// <param name="whileSaving">Runs while the change is being saved (time passing, for example).</param>
    private sealed class Accounts(Action? whileSaving = null) : IIdentityAccountAdminService
    {
        public Task<AdminUsersPageDto> ListUsersAsync(string? search, int page, int pageSize, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IdentityUserSummary?> FindAsync(string userId, CancellationToken ct = default)
            => Task.FromResult<IdentityUserSummary?>(new(userId, "s@test", "S", "س"));
        public Task<bool> IsInRoleAsync(string userId, string role, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> IsLockedOutAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IdentityUserSummary?> ConfirmEmailAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IdentityUserSummary?> ResetTwoFactorAsync(string userId, CancellationToken ct = default)
        {
            whileSaving?.Invoke();
            return Task.FromResult<IdentityUserSummary?>(new(userId, "s@test", "S", "س"));
        }
        public Task<IdentityUserSummary?> SetLockoutAsync(string userId, DateTimeOffset? lockoutEndUtc, CancellationToken ct = default)
        {
            whileSaving?.Invoke();
            return Task.FromResult<IdentityUserSummary?>(new(userId, "s@test", "S", "س"));
        }
        public Task<bool> DeleteAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> AnonymizeAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class Log(List<CancellationToken>? tokens = null) : IActivityLogger
    {
        public Task LogAsync(string action, string targetEntity, string targetId, string details, CancellationToken ct = default, string? actorUserId = null, string? actorEmail = null)
        {
            tokens?.Add(ct);
            return Task.CompletedTask;
        }
        public Task StageAsync(string action, string targetEntity, string targetId, string details, CancellationToken ct = default, string? actorUserId = null, string? actorEmail = null) => Task.CompletedTask;
    }

    /// <summary>Records the order of calls: the cutoff must be set before the live sessions are ended.</summary>
    private sealed class OrderedSessions(List<string> calls, IActiveUserSessionTracker inner) : IActiveUserSessionTracker
    {
        public void RecordActivity(string userId, string userEmail, string roleBadge, string ipAddress, string path, string userAgent) { }
        public IReadOnlyList<ActiveUserSessionDto> GetActiveSessions(int withinMinutes = 30) => [];
        public void EndSessionsStartedBefore(string userId, DateTimeOffset cutoffUtc, SessionEndReason reason, DateTimeOffset? keepSessionStartedAt = null)
        {
            calls.Add("cutoff:" + userId);
            inner.EndSessionsStartedBefore(userId, cutoffUtc, reason, keepSessionStartedAt);
        }
        public SessionCutoff? GetCutoff(string userId) => inner.GetCutoff(userId);
    }

    private sealed class OrderedLive(List<string> calls, List<CancellationToken>? tokens = null) : ILiveSessionTerminator
    {
        public Task EndLiveSessionsAsync(string userId, CancellationToken ct = default)
        {
            calls.Add("live:" + userId);
            tokens?.Add(ct);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task LockingAnAccount_EndsItsOpenConnections_UnlockingDoesNot()
    {
        var clock = TestClock.New();
        var calls = new List<string>();
        var sessions = TestSessions.Tracker(clock);
        var handler = new SetUserLockoutCommandHandler(new Accounts(), Admin(), new OrderedSessions(calls, sessions), new OrderedLive(calls), new Log(), clock, SignInAttemptsFor.New(clock), NewDb());

        await handler.Handle(new SetUserLockoutCommand(TargetId, Lock: true), default);
        Assert.Equal(["cutoff:" + TargetId, "live:" + TargetId], calls);
        Assert.Equal(new SessionCutoff(clock.GetUtcNow(), SessionEndReason.Locked), sessions.GetCutoff(TargetId));

        // Unlocking does nothing to sessions: no new cutoff, no live-session call.
        clock.Advance(TimeSpan.FromMinutes(1));
        await handler.Handle(new SetUserLockoutCommand(TargetId, Lock: false), default);
        Assert.Equal(2, calls.Count);
        Assert.Equal(TestClock.Start, sessions.GetCutoff(TargetId)!.CutoffUtc);
    }

    [Fact]
    public async Task TheLockCutoff_IsTakenAfterTheLockIsSaved()
    {
        // A sign-in that slipped in while the lock was being saved must end too.
        var clock = TestClock.New();
        var sessions = TestSessions.Tracker(clock);
        var handler = new SetUserLockoutCommandHandler(new Accounts(() => clock.Advance(TimeSpan.FromSeconds(2))), Admin(), sessions, new NoLiveSessions(), new Log(), clock, SignInAttemptsFor.New(clock), NewDb());

        await handler.Handle(new SetUserLockoutCommand(TargetId, Lock: true), default);

        Assert.Equal(TestClock.Start.AddSeconds(2), sessions.GetCutoff(TargetId)!.CutoffUtc);
    }

    [Fact]
    public async Task AnAdminTwoFactorReset_EndsEverySessionOfTheUser()
    {
        var clock = TestClock.New();
        var calls = new List<string>();
        var sessions = TestSessions.Tracker(clock);
        var handler = new ResetUserTwoFactorCommandHandler(new Accounts(), Admin(), new OrderedSessions(calls, sessions), new OrderedLive(calls), new Log(), clock);

        var result = await handler.Handle(new ResetUserTwoFactorCommand(TargetId), default);

        Assert.Equal(UserAccountOutcome.Done, result.Outcome);
        Assert.Equal(["cutoff:" + TargetId, "live:" + TargetId], calls);
        Assert.Equal(new SessionCutoff(clock.GetUtcNow(), SessionEndReason.SignedOutEverywhere), sessions.GetCutoff(TargetId));
    }

    [Fact]
    public async Task OnceTheChangeIsSaved_ACancelledRequest_StillEndsLiveSessionsAndWritesTheAudit()
    {
        var clock = TestClock.New();
        var tokens = new List<CancellationToken>();
        using var cancelled = new CancellationTokenSource();
        var handler = new SetUserLockoutCommandHandler(new Accounts(cancelled.Cancel), Admin(), TestSessions.Tracker(clock),
            new OrderedLive([], tokens), new Log(tokens), clock, SignInAttemptsFor.New(clock), NewDb());

        await handler.Handle(new SetUserLockoutCommand(TargetId, Lock: true), cancelled.Token);

        Assert.Equal(2, tokens.Count);
        Assert.All(tokens, t => Assert.False(t.CanBeCanceled));
    }

    // ─── Revoking a role ───

    [Fact]
    public async Task RemovingARole_EndsOpenConnections_AndOnlySessionsStartedBeforeIt()
    {
        var clock = TestClock.New();
        var calls = new List<string>();
        var sessions = TestSessions.Tracker(clock);
        var handler = new RemoveUserRoleCommandHandler(Admin(), new Accounts(), new FakeRoles(roleHolderFound: true, unlockedInRole: 2), new OrderedSessions(calls, sessions), new OrderedLive(calls), new Log(), clock, NewDb());

        await handler.Handle(new RemoveUserRoleCommand(TargetId, AppRoles.Instructor), default);

        Assert.Equal(["cutoff:" + TargetId, "live:" + TargetId], calls);
        var cutoff = sessions.GetCutoff(TargetId)!;
        Assert.Equal(SessionEndReason.RolesChanged, cutoff.Reason);
        // The account is not locked: a sign-in one second later is a new session and is not kicked.
        Assert.True(cutoff.Ends(clock.GetUtcNow().AddMinutes(-10)));
        Assert.False(cutoff.Ends(clock.GetUtcNow().AddSeconds(1)));
    }

    [Fact]
    public async Task DeletingAnAccount_SetsTheCutoff_ThenEndsLiveSessions()
    {
        var clock = TestClock.New();
        var calls = new List<string>();
        var sessions = TestSessions.Tracker(clock);
        // SQLite: the handler deletes an empty instructor profile with ExecuteDelete, which InMemory does not support.
        await using var database = await Madarik.IntegrationTests.Infrastructure.SqliteTestDatabase.CreateAsync(clock);
        await using var db = database.NewContext();
        var handler = new DeleteUserAccountCommandHandler(new DeletableAccounts(), db, Admin(), new OrderedSessions(calls, sessions), new OrderedLive(calls), new Log(), clock);

        var result = await handler.Handle(new DeleteUserAccountCommand(TargetId), default);

        Assert.Equal(UserAccountOutcome.Done, result.Outcome);
        Assert.Equal(["cutoff:" + TargetId, "live:" + TargetId], calls);
        Assert.Equal(SessionEndReason.Deleted, sessions.GetCutoff(TargetId)!.Reason);
    }

    private sealed class DeletableAccounts : IIdentityAccountAdminService
    {
        public Task<AdminUsersPageDto> ListUsersAsync(string? search, int page, int pageSize, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IdentityUserSummary?> FindAsync(string userId, CancellationToken ct = default)
            => Task.FromResult<IdentityUserSummary?>(new(userId, "s@test", "S", "س"));
        public Task<bool> IsInRoleAsync(string userId, string role, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> IsLockedOutAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IdentityUserSummary?> ConfirmEmailAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IdentityUserSummary?> ResetTwoFactorAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IdentityUserSummary?> SetLockoutAsync(string userId, DateTimeOffset? lockoutEndUtc, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(string userId, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> AnonymizeAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    // ─── Ending connections ───

    private sealed class RecordingHub<THub> : IHubContext<THub> where THub : Hub
    {
        public List<(string ConnectionId, string Group)> RemovedFromGroups { get; } = [];
        public List<(string UserId, string Method)> SentToUsers { get; } = [];

        public IHubClients Clients => new HubClients(this);
        public IGroupManager Groups => new GroupManager(this);

        private sealed class GroupManager(RecordingHub<THub> owner) : IGroupManager
        {
            public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken ct = default) => Task.CompletedTask;
            public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken ct = default)
            {
                owner.RemovedFromGroups.Add((connectionId, groupName));
                return Task.CompletedTask;
            }
        }

        private sealed class UserProxy(RecordingHub<THub> owner, string userId) : IClientProxy
        {
            public Task SendCoreAsync(string method, object?[] args, CancellationToken ct = default)
            {
                owner.SentToUsers.Add((userId, method));
                return Task.CompletedTask;
            }
        }

        private sealed class HubClients(RecordingHub<THub> owner) : IHubClients
        {
            public IClientProxy User(string userId) => new UserProxy(owner, userId);
            public IClientProxy All => throw new NotSupportedException();
            public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();
            public IClientProxy Client(string connectionId) => throw new NotSupportedException();
            public IClientProxy Clients(IReadOnlyList<string> connectionIds) => throw new NotSupportedException();
            public IClientProxy Group(string groupName) => throw new NotSupportedException();
            public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();
            public IClientProxy Groups(IReadOnlyList<string> groupNames) => throw new NotSupportedException();
            public IClientProxy Users(IReadOnlyList<string> userIds) => throw new NotSupportedException();
        }
    }

    [Fact]
    public async Task EndingLiveSessions_LeavesEveryLounge_AndTellsBothHubs()
    {
        var connections = new InMemoryCourseChatConnections();
        Guid courseA = Guid.CreateVersion7(), courseB = Guid.CreateVersion7();
        await connections.AddAsync("tab-1", courseA, TargetId);
        await connections.AddAsync("tab-2", courseB, TargetId);
        await connections.AddAsync("someone-else", courseA, "student-2");
        var notifications = new RecordingHub<MadarikNotificationHub>();
        var lounge = new RecordingHub<CourseChatHub>();

        await new LiveSessionTerminator(notifications, lounge, connections, NullLogger<LiveSessionTerminator>.Instance)
            .EndLiveSessionsAsync(TargetId);

        Assert.Equal(
            [("tab-1", CourseChatGroups.GroupName(courseA)), ("tab-2", CourseChatGroups.GroupName(courseB))],
            lounge.RemovedFromGroups.OrderBy(r => r.ConnectionId));
        Assert.Empty(await connections.MembershipsOfAsync(TargetId));
        Assert.Single(await connections.MembershipsOfAsync("student-2"));
        Assert.Equal([(TargetId, LiveSessionTerminator.SessionEndedMethod)], notifications.SentToUsers);
        Assert.Equal([(TargetId, LiveSessionTerminator.SessionEndedMethod)], lounge.SentToUsers);
    }

    // ─── The hub filter ───

    private sealed class Caller(string? userId, DateTimeOffset? sessionStart = null) : HubCallerContext
    {
        public bool Aborted { get; private set; }
        public override string ConnectionId => "conn-1";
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

    private sealed class ProbeHub : Hub
    {
        public void Ping() { }
    }

    private static HubInvocationContext Invocation(HubCallerContext caller)
        => new(caller, new EmptyServices(), new ProbeHub(), typeof(ProbeHub).GetMethod(nameof(ProbeHub.Ping))!, []);

    private sealed class EmptyServices : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    [Fact]
    public async Task ALockedAccount_CannotCallAnyHubMethod_AndIsDisconnected()
    {
        var clock = TestClock.New();
        var sessions = TestSessions.Tracker(clock);
        var caller = new Caller(TargetId, clock.GetUtcNow());
        clock.Advance(TimeSpan.FromMinutes(1));
        sessions.EndSessionsStartedBefore(TargetId, clock.GetUtcNow(), SessionEndReason.Locked);
        var filter = new RevokedUserHubFilter(sessions, new HubSessionRegistry());
        var reached = false;

        await filter.InvokeMethodAsync(Invocation(caller), _ => { reached = true; return ValueTask.FromResult<object?>(null); });

        Assert.False(reached);
        Assert.True(caller.Aborted);
    }

    [Fact]
    public async Task AConnectionFromANewSignInAfterTheCutoff_IsAccepted()
    {
        var clock = TestClock.New();
        var sessions = TestSessions.Tracker(clock);
        sessions.EndSessionsStartedBefore(TargetId, clock.GetUtcNow(), SessionEndReason.RolesChanged);
        clock.Advance(TimeSpan.FromSeconds(1));
        var caller = new Caller(TargetId, clock.GetUtcNow());
        var connected = false;

        await new RevokedUserHubFilter(sessions, new HubSessionRegistry()).OnConnectedAsync(
            new HubLifetimeContext(caller, new EmptyServices(), new ProbeHub()), _ => { connected = true; return Task.CompletedTask; });

        Assert.True(connected);
        Assert.False(caller.Aborted);
    }

    [Fact]
    public async Task AnActiveAccount_PassesThroughTheFilter()
    {
        var filter = new RevokedUserHubFilter(TestSessions.Tracker(TestClock.New()), new HubSessionRegistry());
        var caller = new Caller("student-2");
        var reached = false;

        await filter.InvokeMethodAsync(Invocation(caller), _ => { reached = true; return ValueTask.FromResult<object?>(null); });

        Assert.True(reached);
        Assert.False(caller.Aborted);
    }
}
