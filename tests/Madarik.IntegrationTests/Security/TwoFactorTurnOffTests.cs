using System.Security.Claims;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Domain.Constants;
using Madarik.Infrastructure.Identity;
using Madarik.WebUI.Controllers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;
using static Madarik.IntegrationTests.Security.TwoFactorSetupTests;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// Turning two-factor authentication off, through real Identity (InMemory): the key goes, no "signed in with a second
/// factor" is left behind in the cookie or the cache, staff lose their other sessions and live connections, and a refused
/// save or a wrong code changes nothing. Turning it on is in <see cref="TwoFactorSetupTests"/>.
/// </summary>
public sealed class TwoFactorTurnOffTests
{
    /// <summary>The sign-in cookie as an authenticator sees it: read by AuthenticateAsync, replaced by SignInAsync.</summary>
    private sealed class CookieJar(ClaimsPrincipal signedIn) : IAuthenticationService
    {
        public ClaimsPrincipal Current { get; private set; } = signedIn;

        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme)
            => Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(Current, new AuthenticationProperties(), scheme ?? "Identity.Application")));

        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties)
        {
            Current = principal;
            return Task.CompletedTask;
        }

        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }

    [Fact]
    public async Task TurningTwoFactorOff_RemovesTheKey()
    {
        var (host, controller, _, _) = await ArrangeAsync();
        var shown = ModelOf(await controller.Setup(Password));
        await controller.Enable(CurrentCode(shown.SharedKey!), CancellationToken.None);

        await controller.Disable(CurrentCode(shown.SharedKey!), CancellationToken.None);

        var user = await ReloadAsync(host);
        Assert.False(user.TwoFactorEnabled);
        Assert.Null(await host.Users.GetAuthenticatorKeyAsync(user));
        Assert.False(ModelOf(await controller.Index()).HasPendingSetup);
    }

    [Fact]
    public async Task TurningTwoFactorOff_DropsTheMfaClaimFromTheCookie_AndForgetsTheCachedAnswer()
    {
        var jar = new CookieJar(new ClaimsPrincipal());
        var (host, controller, _, twoFactorStatus) = await ArrangeAsync(authentication: jar);
        var shown = ModelOf(await controller.Setup(Password));
        await controller.Enable(CurrentCode(shown.SharedKey!), CancellationToken.None);
        // Signed in with a code from the app, as the 2FA login page does.
        await jar.SignInAsync(host.Http, null, new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, host.User.Id), new Claim(ClaimTypes.AuthenticationMethod, "pwd"), new Claim("amr", "mfa")],
            "Identity.Application")), null);
        twoFactorStatus.RememberEnabled(host.User.Id, twoFactorStatus.Generation);

        await controller.Disable(CurrentCode(shown.SharedKey!), CancellationToken.None);

        Assert.False((await ReloadAsync(host)).TwoFactorEnabled);
        Assert.Equal(host.User.Id, jar.Current.FindFirstValue(ClaimTypes.NameIdentifier));   // still signed in
        Assert.False(jar.Current.HasClaim("amr", "mfa"));
        Assert.Equal("pwd", jar.Current.FindFirstValue(ClaimTypes.AuthenticationMethod));
        Assert.False(twoFactorStatus.IsKnownEnabled(host.User.Id));
    }

    [Fact]
    public async Task RenamingYourself_PutsTheNewNameInTheCookie_AndKeepsTheSecondFactor()
    {
        // ProfileController.UpdateName refreshes the cookie after the save so the shell greets the new name at once.
        // A staff member who signed in with a code must not lose amr=mfa on that refresh, or the staff 2FA rule sends
        // them back to the security page.
        var jar = new CookieJar(new ClaimsPrincipal());
        var (host, _, _, _) = await ArrangeAsync(authentication: jar);
        await host.Users.SetTwoFactorEnabledAsync(host.User, true);
        await jar.SignInAsync(host.Http, null, new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, host.User.Id), new Claim(ClaimTypes.AuthenticationMethod, "pwd"), new Claim("amr", "mfa")],
            "Identity.Application")), null);

        var user = await ReloadAsync(host);
        user.FullNameEn = "Layla Hassan";
        user.FullNameAr = "ليلى حسن";
        Assert.True((await host.Users.UpdateAsync(user)).Succeeded);
        await host.SignIn.RefreshSignInAsync(user);

        Assert.Equal(host.User.Id, jar.Current.FindFirstValue(ClaimTypes.NameIdentifier));
        Assert.True(jar.Current.HasClaim("amr", "mfa"));
        Assert.Equal("Layla Hassan", jar.Current.FindFirstValue(PersonNameClaims.NameEn));
        Assert.Equal("ليلى حسن", jar.Current.FindFirstValue(PersonNameClaims.NameAr));
    }

    [Theory]
    [InlineData(AppRoles.Admin)]
    [InlineData(AppRoles.Instructor)]
    public async Task StaffTurningTwoFactorOff_EndsTheirOpenLiveConnections(string role)
    {
        // An open hub connection keeps the amr=mfa claim it was opened with; ended, it has to reconnect and is refused.
        var arranged = await ArrangeAsync(role: role);
        var shown = ModelOf(await arranged.Controller.Setup(Password));
        await arranged.Controller.Enable(CurrentCode(shown.SharedKey!), CancellationToken.None);
        Assert.Empty(arranged.LiveSessions.Ended);

        await arranged.Controller.Disable(CurrentCode(shown.SharedKey!), CancellationToken.None);

        Assert.Equal([arranged.Host.User.Id], arranged.LiveSessions.Ended);
    }

    [Theory]
    [InlineData(AppRoles.Admin)]
    [InlineData(AppRoles.Instructor)]
    public async Task StaffTurningTwoFactorOff_EndsTheirOtherSessions_KeepsThisOne_ButNotItsHubConnection(string role)
    {
        // Other devices may have passed the staff 2FA rule with a code: the rotated stamp alone left them up to 2 minutes.
        var thisSessionStart = TimeProvider.System.GetUtcNow().AddHours(-1);
        var otherDeviceStart = TimeProvider.System.GetUtcNow().AddHours(-2);
        var arranged = await ArrangeAsync(thisSessionStart, role: role);
        var shown = ModelOf(await arranged.Controller.Setup(Password));
        await arranged.Controller.Enable(CurrentCode(shown.SharedKey!), CancellationToken.None);
        var beforeDisable = TimeProvider.System.GetUtcNow();

        await arranged.Controller.Disable(CurrentCode(shown.SharedKey!), CancellationToken.None);

        var cutoff = arranged.Sessions.GetCutoff(arranged.Host.User.Id);
        Assert.NotNull(cutoff);
        Assert.True(cutoff.CutoffUtc >= beforeDisable);           // the cutoff of turning it off, not of turning it on
        Assert.Equal(SessionEndReason.SignedOutEverywhere, cutoff.Reason);
        Assert.True(cutoff.Ends(otherDeviceStart));               // other devices are signed out
        Assert.False(cutoff.Ends(thisSessionStart));              // this browser's page requests go on
        Assert.True(cutoff.EndsIgnoringKeep(thisSessionStart));   // but its hub connection is aborted and re-checked
        Assert.True(SessionStartOnSignIn.IsNewSessionRequested(arranged.Host.Http));
    }

    [Fact]
    public async Task AStudentTurningTwoFactorOff_KeepsTheirOtherTabsConnected()
    {
        var arranged = await ArrangeAsync(role: AppRoles.Student);
        var shown = ModelOf(await arranged.Controller.Setup(Password));
        await arranged.Controller.Enable(CurrentCode(shown.SharedKey!), CancellationToken.None);
        var cutoffOfTurningItOn = arranged.Sessions.GetCutoff(arranged.Host.User.Id);

        await arranged.Controller.Disable(CurrentCode(shown.SharedKey!), CancellationToken.None);

        Assert.False((await ReloadAsync(arranged.Host)).TwoFactorEnabled);
        Assert.Empty(arranged.LiveSessions.Ended);
        Assert.Equal(cutoffOfTurningItOn, arranged.Sessions.GetCutoff(arranged.Host.User.Id));   // no new cutoff
    }

    [Fact]
    public async Task TurningTwoFactorOff_WhenRemovingTheKeyIsRefused_StillAuditsItAndEndsTheLiveConnections_AndShowsTheNotSavedNotice()
    {
        var jar = new CookieJar(new ClaimsPrincipal());
        var arranged = await ArrangeAsync(authentication: jar, role: AppRoles.Instructor);
        var shown = ModelOf(await arranged.Controller.Setup(Password));
        await arranged.Controller.Enable(CurrentCode(shown.SharedKey!), CancellationToken.None);
        await jar.SignInAsync(arranged.Host.Http, null, new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, arranged.Host.User.Id), new Claim("amr", "mfa")], "Identity.Application")), null);
        arranged.Host.Refusals.RefuseAfter(1);   // 2FA off is saved, removing the key is refused

        var result = await arranged.Controller.Disable(CurrentCode(shown.SharedKey!), CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);   // not a 500
        Assert.Equal("error", arranged.Controller.TempData[MadarikControllerBase.ToastTypeKey]);
        Assert.False((await arranged.Host.StoredAsync()).TwoFactorEnabled);
        Assert.Contains("TwoFactor.Disabled", arranged.Audit.Actions);
        Assert.Equal([arranged.Host.User.Id], arranged.LiveSessions.Ended);
        Assert.False(jar.Current.HasClaim("amr", "mfa"));   // the cookie no longer says "signed in with a second factor"
    }

    [Fact]
    public async Task TurningTwoFactorOff_ThatIdentityRefusesToSave_KeepsItOn_AndEndsNoLiveConnection()
    {
        var arranged = await ArrangeAsync(role: AppRoles.Admin);
        var shown = ModelOf(await arranged.Controller.Setup(Password));
        await arranged.Controller.Enable(CurrentCode(shown.SharedKey!), CancellationToken.None);
        arranged.TwoFactorStatus.RememberEnabled(arranged.Host.User.Id, arranged.TwoFactorStatus.Generation);
        await arranged.Host.ChangeElsewhereAsync();

        var result = await arranged.Controller.Disable(CurrentCode(shown.SharedKey!), CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("error", arranged.Controller.TempData[MadarikControllerBase.ToastTypeKey]);
        var stored = await arranged.Host.StoredAsync();
        Assert.True(stored.TwoFactorEnabled);
        Assert.Empty(arranged.LiveSessions.Ended);
        Assert.True(arranged.TwoFactorStatus.IsKnownEnabled(arranged.Host.User.Id));
    }

    [Fact]
    public async Task AWrongCode_TurnsNothingOff_AndEndsNoLiveConnection()
    {
        var arranged = await ArrangeAsync(role: AppRoles.Admin);
        var shown = ModelOf(await arranged.Controller.Setup(Password));
        await arranged.Controller.Enable(CurrentCode(shown.SharedKey!), CancellationToken.None);

        await arranged.Controller.Disable("000000", CancellationToken.None);

        Assert.True((await ReloadAsync(arranged.Host)).TwoFactorEnabled);
        Assert.Empty(arranged.LiveSessions.Ended);
    }
}
