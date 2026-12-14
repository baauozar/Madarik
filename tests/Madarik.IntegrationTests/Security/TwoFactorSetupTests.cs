using System.Security.Claims;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Common.Security;
using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// Turning two-factor authentication on, through real Identity (InMemory). Before: a plain GET of /account/security
/// created a key and changed the security stamp (signing the user out everywhere once), and showed the key to anyone
/// holding an open session.
/// </summary>
public sealed class TwoFactorSetupTests
{
    internal const string Password = "Current-Pass-2026!";

    internal sealed record Arranged(IdentityTestHost Host, AccountSecurityController Controller, IActiveUserSessionTracker Sessions, TwoFactorStatusCache TwoFactorStatus)
    {
        public NoLiveSessions LiveSessions { get; init; } = new();

        public RecordingAudit Audit { get; init; } = new();
    }

    /// <param name="sessionStart">The session start time in the signed-in cookie.</param>
    /// <param name="role">A role claim in the signed-in cookie (none: a plain signed-in user).</param>
    internal static async Task<Arranged> ArrangeAsync(
        DateTimeOffset? sessionStart = null, IAuthenticationService? authentication = null, TimeProvider? clock = null, string? role = null)
    {
        var host = await IdentityTestHost.CreateAsync(Password, authentication: authentication, clock: clock);
        if (sessionStart is { } start)
            SessionStartClaim.StampIfMissing(host.Http.User, start);
        if (role is not null)
            ((ClaimsIdentity)host.Http.User.Identity!).AddClaim(new Claim(ClaimTypes.Role, role));
        var sessions = TestSessions.Tracker(TimeProvider.System);
        var liveSessions = new NoLiveSessions();
        var audit = new RecordingAudit();
        var twoFactorStatus = new TwoFactorStatusCache(TimeProvider.System);
        var twoFactor = new TwoFactorService(host.Users, host.SignIn, audit, sessions, liveSessions, twoFactorStatus, clock ?? TimeProvider.System, SignInAttemptsFor.New(clock ?? TimeProvider.System));
        var controller = host.Attach(new AccountSecurityController(
            host.Users,
            host.SignIn,
            twoFactor,
            RecordingProxy<Mediator.ISender>.Create([]),
            new EmailLinkBaseUrl(host.Services.GetRequiredService<IHostEnvironment>(), Options.Create(new AppOptions())), host.SessionEnder));
        return new Arranged(host, controller, sessions, twoFactorStatus) { LiveSessions = liveSessions, Audit = audit };
    }

    internal static async Task<ApplicationUser> ReloadAsync(IdentityTestHost host) => (await host.Users.FindByIdAsync(host.User.Id))!;

    internal static AccountSecurityViewModel ModelOf(IActionResult result)
        => Assert.IsType<AccountSecurityViewModel>(Assert.IsType<ViewResult>(result).Model);

    internal static string CurrentCode(string base32Key) => Totp.Code(base32Key);

    [Fact]
    public async Task OpeningSecurityPage_DoesNotChangeTheSecurityStamp()
    {
        var (host, controller, _, _) = await ArrangeAsync();
        var stampBefore = (await ReloadAsync(host)).SecurityStamp;

        var model = ModelOf(await controller.Index());
        await controller.Index();

        var user = await ReloadAsync(host);
        Assert.Equal(stampBefore, user.SecurityStamp);
        Assert.Null(await host.Users.GetAuthenticatorKeyAsync(user));
        Assert.Null(model.SharedKey);
        Assert.Null(model.QrCodeDataUri);
        Assert.False(model.HasPendingSetup);
    }

    [Fact]
    public async Task Setup_RequiresCurrentPassword_AndCountsFailuresTowardLockout()
    {
        var (host, controller, _, _) = await ArrangeAsync();

        var result = await controller.Setup("not-the-password");

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("error", controller.TempData[MadarikControllerBase.ToastTypeKey]);
        var user = await ReloadAsync(host);
        Assert.Equal(1, await host.Users.GetAccessFailedCountAsync(user));
        Assert.Null(await host.Users.GetAuthenticatorKeyAsync(user));

        for (var i = 0; i < 4; i++)
            await controller.Setup("not-the-password");
        user = await ReloadAsync(host);
        Assert.True(await host.Users.IsLockedOutAsync(user));

        // Locked: even the right password shows no key.
        Assert.IsType<RedirectToActionResult>(await controller.Setup(Password));
        Assert.Null(await host.Users.GetAuthenticatorKeyAsync(await ReloadAsync(host)));
    }

    [Fact]
    public async Task AuthenticatorKey_IsShownOnlyAfterPasswordCheck()
    {
        var (host, controller, _, _) = await ArrangeAsync();
        var stampBefore = (await ReloadAsync(host)).SecurityStamp;

        var shown = ModelOf(await controller.Setup(Password));

        var user = await ReloadAsync(host);
        var stored = await host.Users.GetAuthenticatorKeyAsync(user);
        Assert.False(string.IsNullOrWhiteSpace(stored));
        Assert.Equal(stored!.ToLowerInvariant(), shown.SharedKey!.Replace(" ", string.Empty));
        Assert.StartsWith("data:image/png;base64,", shown.QrCodeDataUri);
        Assert.Equal(stampBefore, user.SecurityStamp);   // a pending setup signs nobody out

        // The page afterwards offers the code step, but never shows the key again.
        var later = ModelOf(await controller.Index());
        Assert.True(later.HasPendingSetup);
        Assert.Null(later.SharedKey);

        // Showing a new key replaces the pending one.
        await controller.Setup(Password);
        Assert.NotEqual(stored, await host.Users.GetAuthenticatorKeyAsync(await ReloadAsync(host)));
    }

    [Fact]
    public async Task Enable_WithoutSetup_IsRefused()
    {
        var (host, controller, sessions, _) = await ArrangeAsync();

        var result = await controller.Enable("123456", CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("warning", controller.TempData[MadarikControllerBase.ToastTypeKey]);
        var user = await ReloadAsync(host);
        Assert.False(user.TwoFactorEnabled);
        Assert.Equal(0, await host.Users.GetAccessFailedCountAsync(user));
        Assert.Null(sessions.GetCutoff(host.User.Id));
    }

    [Fact]
    public async Task EnablingTwoFactor_EndsOtherSessions_KeepsThisOne()
    {
        var thisSessionStart = TimeProvider.System.GetUtcNow().AddHours(-1);
        var otherDeviceStart = TimeProvider.System.GetUtcNow().AddHours(-2);
        var (host, controller, sessions, _) = await ArrangeAsync(thisSessionStart);
        var shown = ModelOf(await controller.Setup(Password));
        var stampBefore = (await ReloadAsync(host)).SecurityStamp;

        var result = await controller.Enable(CurrentCode(shown.SharedKey!), CancellationToken.None);

        var model = ModelOf(result);
        Assert.True(model.IsTwoFactorEnabled);
        Assert.Equal(10, model.NewRecoveryCodes!.Length);
        var user = await ReloadAsync(host);
        Assert.True(user.TwoFactorEnabled);
        Assert.NotEqual(stampBefore, user.SecurityStamp);

        var cutoff = sessions.GetCutoff(host.User.Id);
        Assert.NotNull(cutoff);
        Assert.Equal(SessionEndReason.SignedOutEverywhere, cutoff.Reason);
        Assert.True(cutoff.Ends(otherDeviceStart));               // the other device is signed out
        Assert.False(cutoff.Ends(thisSessionStart));              // this browser's current cookie still works
        Assert.True(SessionStartOnSignIn.IsNewSessionRequested(host.Http));   // and its new cookie starts after the cutoff
    }

    [Fact]
    public async Task EnablingTwoFactor_FromACookieWithoutSessionStart_KeepsThisDeviceSignedIn()
    {
        var (host, controller, sessions, _) = await ArrangeAsync(sessionStart: null);
        sessions.RecordActivity(host.User.Id, "learner@test.local", "Student", "10.0.0.1", "/account/security", "UA");
        var shown = ModelOf(await controller.Setup(Password));

        await controller.Enable(CurrentCode(shown.SharedKey!), CancellationToken.None);

        var cutoff = sessions.GetCutoff(host.User.Id);
        Assert.NotNull(cutoff);
        Assert.Equal(SessionCutoff.LegacySessionStart, cutoff.KeepSessionStartedAt);
        Assert.False(cutoff.Ends(SessionStartClaim.Read(host.Http.User)));   // a request racing the response is not signed out
        Assert.True(cutoff.Ends(TimeProvider.System.GetUtcNow().AddHours(-2)));   // other devices are
        Assert.Contains(sessions.GetActiveSessions(), s => s.UserId == host.User.Id);
    }

    [Fact]
    public async Task AWrongCode_EnablesNothing_AndEndsNoSession()
    {
        var (host, controller, sessions, _) = await ArrangeAsync(TimeProvider.System.GetUtcNow().AddHours(-1));
        await controller.Setup(Password);

        await controller.Enable("000000", CancellationToken.None);

        Assert.False((await ReloadAsync(host)).TwoFactorEnabled);
        Assert.Null(sessions.GetCutoff(host.User.Id));
        Assert.True(ModelOf(await controller.Index()).HasPendingSetup);   // the code step is still offered
    }

    [Fact]
    public async Task WrongCodesAtTheEnableStep_CountTowardLockout_AndALockedAccountCannotEnable()
    {
        var (host, controller, _, _) = await ArrangeAsync(TimeProvider.System.GetUtcNow().AddHours(-1));
        await controller.Setup(Password);

        await controller.Enable("000000", CancellationToken.None);
        Assert.Equal(1, await host.Users.GetAccessFailedCountAsync(await ReloadAsync(host)));

        for (var i = 0; i < 4; i++)
            await controller.Enable("000000", CancellationToken.None);
        var user = await ReloadAsync(host);
        Assert.True(await host.Users.IsLockedOutAsync(user));

        // Locked: even the right code turns nothing on (someone with an open session cannot keep guessing).
        var key = await host.Users.GetAuthenticatorKeyAsync(user);
        await controller.Enable(Totp.Code(key!), CancellationToken.None);
        Assert.False((await ReloadAsync(host)).TwoFactorEnabled);
    }

    [Fact]
    public async Task AnAdminTwoFactorReset_RemovesTheKey()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        await AuthenticatorKeys.CreatePendingAsync(host.Users, host.User, TestClock.Start);
        await host.Users.SetTwoFactorEnabledAsync(host.User, true);
        var twoFactorStatus = new TwoFactorStatusCache(TestClock.New());
        twoFactorStatus.RememberEnabled(host.User.Id, twoFactorStatus.Generation);

        var reset = await new IdentityAccountAdminService(host.Users, null!, TestClock.New(), twoFactorStatus).ResetTwoFactorAsync(host.User.Id);

        Assert.NotNull(reset);
        var user = await ReloadAsync(host);
        Assert.False(user.TwoFactorEnabled);
        Assert.Null(await host.Users.GetAuthenticatorKeyAsync(user));
        Assert.Null(await host.Users.GetAuthenticationTokenAsync(user, AuthenticatorKeys.LoginProvider, AuthenticatorKeys.PendingSinceName));
        Assert.False(twoFactorStatus.IsKnownEnabled(host.User.Id));
    }

    // ─── pending setup expiry ───

    [Fact]
    public async Task APendingSetup_ExpiresAfter15Minutes()
    {
        var clock = new FakeTimeProvider(TimeProvider.System.GetUtcNow());
        var (host, controller, sessions, _) = await ArrangeAsync(clock: clock);
        await controller.Setup(Password);

        clock.Advance(AuthenticatorKeys.PendingLifetime - TimeSpan.FromSeconds(1));
        Assert.True(ModelOf(await controller.Index()).HasPendingSetup);

        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.False(ModelOf(await controller.Index()).HasPendingSetup);
        var result = await controller.Enable("123456", CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("warning", controller.TempData[MadarikControllerBase.ToastTypeKey]);   // "start the setup first", the code is not even checked
        Assert.Equal(0, await host.Users.GetAccessFailedCountAsync(await ReloadAsync(host)));
        Assert.False((await ReloadAsync(host)).TwoFactorEnabled);
        Assert.Null(sessions.GetCutoff(host.User.Id));
    }

    [Fact]
    public async Task AKeyWithoutASetupTime_IsNotAPendingSetup()
    {
        var (host, controller, _, _) = await ArrangeAsync();
        await host.Users.SetAuthenticationTokenAsync(host.User, AuthenticatorKeys.LoginProvider, AuthenticatorKeys.Name, host.Users.GenerateNewAuthenticatorKey());

        Assert.False(ModelOf(await controller.Index()).HasPendingSetup);
    }

    // ─── Identity refuses the save (the account changed meanwhile) ───

    [Fact]
    public async Task EnablingTwoFactor_ThatIdentityRefusesToSave_TurnsNothingOn_AndEndsNoSession()
    {
        var arranged = await ArrangeAsync(TimeProvider.System.GetUtcNow().AddHours(-1));
        var shown = ModelOf(await arranged.Controller.Setup(Password));
        await arranged.Host.ChangeElsewhereAsync();   // the controller's copy of the account is now stale

        var result = await arranged.Controller.Enable(CurrentCode(shown.SharedKey!), CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("error", arranged.Controller.TempData[MadarikControllerBase.ToastTypeKey]);
        Assert.False((await arranged.Host.StoredAsync()).TwoFactorEnabled);
        Assert.Null(arranged.Sessions.GetCutoff(arranged.Host.User.Id));
    }
}
