using System.Globalization;
using System.Security.Claims;
using Madarik.Application.Common.Interfaces;
using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.Infrastructure;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Controllers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// The second factor holds for an account whose recovery codes are all used (Identity matched an empty code against an
/// empty list), and its guesses are limited by an atomic per-account counter, not only by Identity's lockout, which
/// loses increments when parallel posts load the same account.
/// </summary>
public sealed class SecondFactorCannotBeSkippedOrOutpacedTests
{
    private const string Password = "Right-Pass-2026!";

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AnEmptyRecoveryCode_NeverSignsIn_AnAccountWithNoCodesLeft(string typed)
    {
        var (host, controller, _) = await TwoFactorStepAsync();

        var result = await controller.LoginWithRecoveryCode(typed, rememberMe: false);

        Assert.IsType<ViewResult>(result);   // the form again, not the redirect of a completed sign-in
        Assert.False(controller.ModelState.IsValid);
        Assert.False(await host.Users.IsLockedOutAsync(host.User));   // a code that cannot exist is not a guess
    }

    [Fact]
    public async Task ARecoveryCode_TypedInLowerCaseWithoutTheDash_StillWorks()
    {
        var (host, controller, _) = await TwoFactorStepAsync();
        var code = (await host.Users.GenerateNewTwoFactorRecoveryCodesAsync(host.User, 1))!.Single();

        var result = await controller.LoginWithRecoveryCode(code.Replace("-", string.Empty).ToLowerInvariant(), rememberMe: false);

        Assert.IsNotType<ViewResult>(result);   // signed in: redirected on
    }

    [Fact]
    public async Task WrongAppCodes_ArePausedByTheAccountsOwnCounter_EvenWhenIdentityLosesItsCount()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var (host, controller, _) = await TwoFactorStepAsync();
        var paused = host.Localizer["Ctl_SiteAccount_AccountLockedDueToInvalid2FA"].Value;

        var messages = new List<string?>();
        for (var i = 0; i < 6; i++)
        {
            controller.ModelState.Clear();
            await controller.LoginWith2fa("000000", rememberMe: false);
            messages.Add(controller.ModelState[string.Empty]?.Errors.Last().ErrorMessage);
            // Parallel posts that loaded the account at the same count lose their increments: Identity alone would
            // never lock. The counter still pauses after five.
            _ = await host.Users.ResetAccessFailedCountAsync(host.User);
        }

        Assert.All(messages.Take(5), m => Assert.NotEqual(paused, m));
        Assert.Equal(paused, messages[5]);
    }

    [Fact]
    public async Task TheStore_RefusesAnEmptyRecoveryCode_ForAnAccountWithNoCodes()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var db = database.NewContext();
        var user = new ApplicationUser { Id = "u1", UserName = "u1@test", Email = "u1@test" };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var store = new ProtectedUserStore(db, new EphemeralDataProtectionProvider());

        Assert.False(await store.RedeemCodeAsync(user, string.Empty, default));
        Assert.False(await store.RedeemCodeAsync(user, " ", default));
    }

    [Fact]
    public async Task TurningOff2FA_WithAnEmptyCode_IsRefused_WhenNoRecoveryCodesAreLeft()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        await TurnOnWithoutCodesAsync(host);
        var twoFactor = TestTwoFactor.Service(host);

        Assert.Equal(TwoFactorOutcome.InvalidCode, await twoFactor.DisableAsync(host.Http, host.User, string.Empty));
        Assert.True((await host.StoredAsync()).TwoFactorEnabled);
    }

    [Fact]
    public async Task TurningOff2FA_WhenItIsAlreadyOff_ChecksNothing()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        _ = await host.Users.AccessFailedAsync(host.User);
        var twoFactor = TestTwoFactor.Service(host);

        Assert.Equal(TwoFactorOutcome.AlreadyInThatState, await twoFactor.DisableAsync(host.Http, host.User, string.Empty));
        Assert.Equal(1, await host.Users.GetAccessFailedCountAsync(host.User));   // an empty "code" did not reset the count
    }

    [Fact]
    public async Task SecurityPageCodes_ArePausedByTheAccountsOwnCounter_EvenWhenIdentityLosesItsCount()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        await TurnOnWithoutCodesAsync(host);
        var twoFactor = TestTwoFactor.Service(host);

        var outcomes = new List<TwoFactorOutcome>();
        for (var i = 0; i < 6; i++)
        {
            outcomes.Add(await twoFactor.DisableAsync(host.Http, host.User, "000000"));
            _ = await host.Users.ResetAccessFailedCountAsync(host.User);   // as if parallel posts had lost the increment
        }

        Assert.All(outcomes.Take(5), o => Assert.Equal(TwoFactorOutcome.InvalidCode, o));
        Assert.Equal(TwoFactorOutcome.LockedOut, outcomes[5]);
    }

    [Fact]
    public async Task SecurityPagePasswordChecks_ArePausedByTheAccountsOwnCounter()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        var twoFactor = TestTwoFactor.Service(host);

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(TwoFactorOutcome.WrongPassword, await twoFactor.CheckCurrentPasswordAsync(host.User, "guessing-123"));
            _ = await host.Users.ResetAccessFailedCountAsync(host.User);
        }

        Assert.Equal(TwoFactorOutcome.LockedOut, await twoFactor.CheckCurrentPasswordAsync(host.User, Password));
    }

    [Fact]
    public async Task TurningOn2FA_WhenItsRecoveryCodesCannotBeSaved_LeavesItOff()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        var twoFactor = TestTwoFactor.Service(host);
        var setup = await twoFactor.StartSetupAsync(host.User, Password, default);
        var code = Totp.Code(setup.Key!);

        host.Refusals.RefuseAfter(0);   // the save of the recovery codes is refused
        var enabled = await twoFactor.EnableAsync(host.Http, host.User, code);
        host.Refusals.Stop();

        Assert.Equal(TwoFactorOutcome.Done, setup.Outcome);
        Assert.Equal(TwoFactorOutcome.NotSaved, enabled.Outcome);
        Assert.False((await host.StoredAsync()).TwoFactorEnabled);
    }

    /// <summary>2FA on with an authenticator key, and no recovery codes stored (all used).</summary>
    private static async Task TurnOnWithoutCodesAsync(IdentityTestHost host)
    {
        Assert.True((await host.Users.ResetAuthenticatorKeyAsync(host.User)).Succeeded);
        Assert.True((await host.Users.SetTwoFactorEnabledAsync(host.User, true)).Succeeded);
        Assert.Equal(0, await host.Users.CountRecoveryCodesAsync(host.User));
    }

    /// <summary>The second sign-in step: the password was right, so the 2FA cookie names the account.</summary>
    private static async Task<(IdentityTestHost Host, AccountController Controller, PendingSecondFactor Auth)> TwoFactorStepAsync()
    {
        var auth = new PendingSecondFactor();
        var clock = TestClock.New();
        var host = await IdentityTestHost.CreateAsync(Password, signedIn: false, authentication: auth, clock: clock);
        auth.UserId = host.User.Id;
        await TurnOnWithoutCodesAsync(host);
        var controller = host.Attach(new AccountController(RecordingProxy<IActivityLogger>.Create(), host.Users, host.SignIn,
            SignInAttemptsFor.New(clock), host.SessionEnder, TestKnownDevices.New(clock), TestEmailKeys.Instance, TestHumanCheck.SignInOff()));
        return (host, controller, auth);
    }

    /// <summary>Answers the 2FA cookie's scheme with the account that passed the password step.</summary>
    private sealed class PendingSecondFactor : IAuthenticationService
    {
        public string UserId { get; set; } = string.Empty;

        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme)
        {
            if (scheme != IdentityConstants.TwoFactorUserIdScheme)
                return Task.FromResult(AuthenticateResult.NoResult());
            var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, UserId)], scheme));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, scheme)));
        }

        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }
}
