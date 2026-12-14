using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Admin;
using Madarik.Domain.Constants;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// An admin lock, unlock or 2FA reset that Identity refuses to save (another admin changed the account a moment ago, so
/// its concurrency stamp moved on) used to be reported as done: the results were ignored, so the admin saw "locked", an
/// audit row said so and the user's sessions were cut while the account was not locked at all. Real Identity on InMemory.
/// </summary>
public sealed class RefusedAccountChangesTests
{
    private const string Password = "Str0ng!Passw0rd#2026";

    private static TestUser Admin() => new("admin-1", AppRoles.Admin) { Email = "admin@test", DisplayName = "Admin" };

    private static IdentityAccountAdminService Accounts(IdentityTestHost host, TwoFactorStatusCache? cache = null)
        => new(host.Users, null!, TestClock.New(), cache ?? new TwoFactorStatusCache(TestClock.New()));

    /// <summary>The context Identity saves on, as the handler gets it in a real request.</summary>
    private static AppDbContext Db(IdentityTestHost host) => host.Services.GetRequiredService<AppDbContext>();

    /// <summary>The service as a new admin request gets it (its own scope), for a retry.</summary>
    private static IdentityAccountAdminService AccountsOfANewRequest(IdentityTestHost host)
        => new(host.UsersOfANewRequest(), null!, TestClock.New(), new TwoFactorStatusCache(TestClock.New()));

    private static async Task<ApplicationUserState> StateAsync(IdentityTestHost host)
    {
        var users = host.UsersOfANewRequest();
        var user = (await users.FindByIdAsync(host.User.Id))!;
        return new ApplicationUserState(
            user.TwoFactorEnabled,
            await users.GetAuthenticatorKeyAsync(user),
            await users.GetAuthenticationTokenAsync(user, AuthenticatorKeys.LoginProvider, AuthenticatorKeys.PendingSinceName),
            user.LockoutEnd,
            user.SecurityStamp);
    }

    private sealed record ApplicationUserState(bool TwoFactorEnabled, string? Key, string? PendingSince, DateTimeOffset? LockoutEnd, string? Stamp);

    // ─── a change Identity refuses part-way: what was saved is audited and cut, and a retry finishes it ───

    [Fact]
    public async Task ATwoFactorResetRefusedAfterTurningItOff_IsAuditedAndEndsTheSessions_AndARetryRemovesTheKey()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        await AuthenticatorKeys.CreatePendingAsync(host.Users, host.User, TestClock.Start);
        Assert.True((await host.Users.SetTwoFactorEnabledAsync(host.User, true)).Succeeded);
        var clock = TestClock.New();
        var sessions = TestSessions.Tracker(clock);
        var live = new NoLiveSessions();
        var audit = new RecordingAudit();
        host.Refusals.RefuseAfter(1);   // 2FA off is saved, removing the key is refused

        var first = await new ResetUserTwoFactorCommandHandler(Accounts(host), Admin(), sessions, live, audit, clock)
            .Handle(new ResetUserTwoFactorCommand(host.User.Id), default);

        Assert.Equal(UserAccountOutcome.NotSaved, first.Outcome);
        var partly = await StateAsync(host);
        Assert.False(partly.TwoFactorEnabled);
        Assert.NotNull(partly.Key);
        Assert.Equal(SessionEndReason.SignedOutEverywhere, sessions.GetCutoff(host.User.Id)?.Reason);
        Assert.Equal([host.User.Id], live.Ended);
        var row = Assert.Single(audit.Rows);
        Assert.Equal("ResetTwoFactor", row.Action);
        Assert.Contains("partly saved: two-factor turned off", row.Details, StringComparison.Ordinal);

        // The admin retries: 2FA is already off, the key is still there, so the reset is not "nothing to change".
        host.Refusals.Stop();
        var retry = await new ResetUserTwoFactorCommandHandler(AccountsOfANewRequest(host), Admin(), sessions, live, audit, clock)
            .Handle(new ResetUserTwoFactorCommand(host.User.Id), default);

        Assert.Equal(UserAccountOutcome.Done, retry.Outcome);
        var done = await StateAsync(host);
        Assert.Null(done.Key);
        Assert.Null(done.PendingSince);
        Assert.NotEqual(partly.Stamp, done.Stamp);
        Assert.Equal(["ResetTwoFactor", "ResetTwoFactor"], audit.Actions);

        // Only now is there nothing left to do.
        var again = await new ResetUserTwoFactorCommandHandler(AccountsOfANewRequest(host), Admin(), sessions, live, audit, clock)
            .Handle(new ResetUserTwoFactorCommand(host.User.Id), default);
        Assert.Equal(UserAccountOutcome.NothingToChange, again.Outcome);
        Assert.Equal(2, audit.Rows.Count);
    }

    [Fact]
    public async Task ALockRefusedAfterItsEndDateWasSaved_IsAuditedAndEndsTheSessions_AndARetryFinishesIt()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        var stampBefore = (await StateAsync(host)).Stamp;
        var clock = TestClock.New();
        var sessions = TestSessions.Tracker(clock);
        var live = new NoLiveSessions();
        var audit = new RecordingAudit();
        host.Refusals.RefuseAfter(1);   // the end date is saved, the new security stamp is refused

        var first = await new SetUserLockoutCommandHandler(Accounts(host), Admin(), sessions, live, audit, clock, SignInAttemptsFor.New(clock), Db(host))
            .Handle(new SetUserLockoutCommand(host.User.Id, Lock: true), default);

        Assert.Equal(UserAccountOutcome.NotSaved, first.Outcome);
        var partly = await StateAsync(host);
        Assert.NotNull(partly.LockoutEnd);
        Assert.Equal(stampBefore, partly.Stamp);
        Assert.Equal(SessionEndReason.Locked, sessions.GetCutoff(host.User.Id)?.Reason);
        Assert.Equal([host.User.Id], live.Ended);
        var row = Assert.Single(audit.Rows);
        Assert.Equal("LockUserAccount", row.Action);
        Assert.Contains("partly saved", row.Details, StringComparison.Ordinal);

        host.Refusals.Stop();
        var retry = await new SetUserLockoutCommandHandler(AccountsOfANewRequest(host), Admin(), sessions, live, audit, clock, SignInAttemptsFor.New(clock), Db(host))
            .Handle(new SetUserLockoutCommand(host.User.Id, Lock: true), default);

        Assert.Equal(UserAccountOutcome.Done, retry.Outcome);
        Assert.NotEqual(stampBefore, (await StateAsync(host)).Stamp);
        Assert.Equal(["LockUserAccount", "LockUserAccount"], audit.Actions);
    }

    [Fact]
    public async Task ATwoFactorResetForAnAccountWithOnlyALeftoverKey_RemovesIt()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        await AuthenticatorKeys.CreatePendingAsync(host.Users, host.User, TestClock.Start);

        var reset = await AccountsOfANewRequest(host).ResetTwoFactorAsync(host.User.Id);

        Assert.NotNull(reset);
        Assert.Null((await StateAsync(host)).Key);
        Assert.Null(await AccountsOfANewRequest(host).ResetTwoFactorAsync(host.User.Id));
    }

    [Fact]
    public async Task ALockIdentityRefusesToSave_Throws_AndLeavesTheAccountUnlocked()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        await host.ChangeElsewhereAsync();

        await Assert.ThrowsAsync<IdentityChangeRefusedException>(() =>
            Accounts(host).SetLockoutAsync(host.User.Id, TestClock.Start.AddDays(30)));

        Assert.Null((await host.StoredAsync()).LockoutEnd);
    }

    [Fact]
    public async Task ARefusedLock_IsReportedAsNotSaved_WithNoSessionCutoff_NoLiveSessionEnd_AndNoAudit()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        var clock = TestClock.New();
        var sessions = TestSessions.Tracker(clock);
        var live = new NoLiveSessions();
        var audit = new RecordingAudit();
        var handler = new SetUserLockoutCommandHandler(Accounts(host), Admin(), sessions, live, audit, clock, SignInAttemptsFor.New(clock), Db(host));
        await host.ChangeElsewhereAsync();

        var result = await handler.Handle(new SetUserLockoutCommand(host.User.Id, Lock: true), default);

        Assert.Equal(UserAccountOutcome.NotSaved, result.Outcome);
        Assert.False(result.Changed);
        Assert.Null(sessions.GetCutoff(host.User.Id));
        Assert.Empty(live.Ended);
        Assert.Empty(audit.Actions);
        Assert.Null((await host.StoredAsync()).LockoutEnd);
    }

    [Fact]
    public async Task ARefusedUnlock_IsReportedAsNotSaved_AndNotAudited()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        Assert.True((await host.Users.SetLockoutEndDateAsync(host.User, TestClock.Start.AddDays(30))).Succeeded);
        var audit = new RecordingAudit();
        var handler = new SetUserLockoutCommandHandler(Accounts(host), Admin(), TestSessions.Tracker(TestClock.New()), new NoLiveSessions(), audit, TestClock.New(), SignInAttemptsFor.New(TimeProvider.System), Db(host));
        await host.ChangeElsewhereAsync();

        var result = await handler.Handle(new SetUserLockoutCommand(host.User.Id, Lock: false), default);

        Assert.Equal(UserAccountOutcome.NotSaved, result.Outcome);
        Assert.Empty(audit.Actions);
        Assert.Equal(TestClock.Start.AddDays(30), (await host.StoredAsync()).LockoutEnd);
    }

    [Fact]
    public async Task ARefusedTwoFactorReset_IsReportedAsNotSaved_AndLeavesTwoFactorOn()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        Assert.True((await host.Users.SetTwoFactorEnabledAsync(host.User, true)).Succeeded);
        var clock = TestClock.New();
        var sessions = TestSessions.Tracker(clock);
        var live = new NoLiveSessions();
        var audit = new RecordingAudit();
        var handler = new ResetUserTwoFactorCommandHandler(Accounts(host), Admin(), sessions, live, audit, clock);
        await host.ChangeElsewhereAsync();

        var result = await handler.Handle(new ResetUserTwoFactorCommand(host.User.Id), default);

        Assert.Equal(UserAccountOutcome.NotSaved, result.Outcome);
        Assert.True((await host.StoredAsync()).TwoFactorEnabled);
        Assert.Null(sessions.GetCutoff(host.User.Id));
        Assert.Empty(live.Ended);
        Assert.Empty(audit.Actions);
    }

    [Fact]
    public async Task TheAdmin_SeesAFailureNotice_ForAChangeThatWasNotSaved()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        var sender = RecordingProxy<Mediator.ISender>.Create(respond: _ => UserAccountResult.Of(UserAccountOutcome.NotSaved, "s@test"));
        var controller = host.Attach(new Madarik.WebUI.Areas.Admin.Controllers.UsersController(sender));

        await controller.ToggleLockout(host.User.Id, lockAccount: true, CancellationToken.None);
        Assert.Equal("error", controller.TempData[Madarik.WebUI.Controllers.MadarikControllerBase.ToastTypeKey]);
        Assert.Equal(host.Localizer["Identity_DefaultError"].Value, controller.TempData[Madarik.WebUI.Controllers.MadarikControllerBase.NoticeKey]);

        controller.TempData.Clear();
        await controller.ResetTwoFactor(host.User.Id, CancellationToken.None);
        Assert.Equal("error", controller.TempData[Madarik.WebUI.Controllers.MadarikControllerBase.ToastTypeKey]);
    }

    [Fact]
    public async Task ASavedLock_IsStillDone()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        var clock = TestClock.New();
        var sessions = TestSessions.Tracker(clock);
        var audit = new RecordingAudit();
        var handler = new SetUserLockoutCommandHandler(Accounts(host), Admin(), sessions, new NoLiveSessions(), audit, clock, SignInAttemptsFor.New(clock), Db(host));

        var result = await handler.Handle(new SetUserLockoutCommand(host.User.Id, Lock: true), default);

        Assert.Equal(UserAccountOutcome.Done, result.Outcome);
        Assert.NotNull((await host.StoredAsync()).LockoutEnd);
        Assert.NotNull(sessions.GetCutoff(host.User.Id));
        Assert.Equal(["LockUserAccount"], audit.Actions);
    }
}
