using System.Security.Claims;
using Madarik.Domain.Constants;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// A student may tick "trust this browser"; staff are never offered it. A browser remembered while the account was a
/// student must not let it sign in with the password alone once it has become an instructor or admin.
/// </summary>
public sealed class StaffNeverSkipTheCodeOnARememberedBrowserTests
{
    private const string Password = "Remembered-Browser-1!";

    /// <summary>A browser that carries a valid "trust this browser" cookie for the given user.</summary>
    private sealed class RememberedBrowser(Func<string> userId) : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme)
        {
            if (scheme != IdentityConstants.TwoFactorRememberMeScheme) return Task.FromResult(AuthenticateResult.NoResult());
            var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, userId())], scheme));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, scheme)));
        }
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }

    private static async Task<IdentityTestHost> StudentWithARememberedBrowserAsync()
    {
        string? id = null;
        var host = await IdentityTestHost.CreateAsync(Password, authentication: new RememberedBrowser(() => id!));
        id = host.User.Id;
        Assert.True((await host.Users.SetTwoFactorEnabledAsync(host.User, true)).Succeeded);
        return host;
    }

    [Fact]
    public async Task AStudent_IsStillLetInByTheRememberedBrowser()
    {
        var host = await StudentWithARememberedBrowserAsync();

        Assert.True(await host.SignIn.IsTwoFactorClientRememberedAsync(host.User));
        var result = await host.SignIn.PasswordSignInAsync(host.User, Password, isPersistent: false, lockoutOnFailure: true);
        Assert.True(result.Succeeded);
    }

    [Theory]
    [InlineData(AppRoles.Instructor)]
    [InlineData(AppRoles.Admin)]
    public async Task AfterBecomingStaff_TheSameBrowserMustEnterTheCode(string role)
    {
        var host = await StudentWithARememberedBrowserAsync();
        var roles = host.Services.GetRequiredService<RoleManager<IdentityRole>>();
        Assert.True((await roles.CreateAsync(new IdentityRole(role))).Succeeded);
        Assert.True((await host.Users.AddToRoleAsync(host.User, role)).Succeeded);

        Assert.False(await host.SignIn.IsTwoFactorClientRememberedAsync(host.User));
        var result = await host.SignIn.PasswordSignInAsync(host.User, Password, isPersistent: false, lockoutOnFailure: true);
        Assert.True(result.RequiresTwoFactor);
    }
}
