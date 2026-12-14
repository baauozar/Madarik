using Madarik.Application.Common.Options;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// Turning off two-factor authentication from an open session: a wrong code counts toward lockout, and after lockout even the right code is not accepted.
/// </summary>
public sealed class TwoFactorCodesCountTowardLockoutTests
{
    private const string Password = "Current-Pass-2026!";

    [Fact]
    public async Task WrongCodes_LockTheAccount_AndARecoveryCodeIsRefusedWhileLocked()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        await host.Users.SetTwoFactorEnabledAsync(host.User, true);
        var recoveryCodes = (await host.Users.GenerateNewTwoFactorRecoveryCodesAsync(host.User, 2))!.ToList();
        var controller = Controller(host);

        for (var i = 0; i < 5; i++)
            await controller.Disable("000000", CancellationToken.None);

        var user = await host.Users.FindByIdAsync(host.User.Id);
        Assert.True(await host.Users.IsLockedOutAsync(user!));

        var result = await controller.Disable(recoveryCodes[0], CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("error", controller.TempData[MadarikControllerBase.ToastTypeKey]);
        user = await host.Users.FindByIdAsync(host.User.Id);
        Assert.True(await host.Users.GetTwoFactorEnabledAsync(user!));          // still on
        Assert.Equal(2, await host.Users.CountRecoveryCodesAsync(user!));       // the code was not spent
    }

    [Fact]
    public async Task AValidRecoveryCode_TurnsTwoFactorOff_AndResetsTheFailureCount()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        await host.Users.SetTwoFactorEnabledAsync(host.User, true);
        var recoveryCodes = (await host.Users.GenerateNewTwoFactorRecoveryCodesAsync(host.User, 2))!.ToList();
        var controller = Controller(host);

        await controller.Disable("000000", CancellationToken.None);
        await controller.Disable(recoveryCodes[0], CancellationToken.None);

        var user = await host.Users.FindByIdAsync(host.User.Id);
        Assert.False(await host.Users.GetTwoFactorEnabledAsync(user!));
        Assert.Equal(0, await host.Users.GetAccessFailedCountAsync(user!));
        Assert.Equal("success", controller.TempData[MadarikControllerBase.ToastTypeKey]);
    }

    private static AccountSecurityController Controller(IdentityTestHost host) => host.Attach(new AccountSecurityController(
        host.Users,
        host.SignIn,
        TestTwoFactor.Service(host),
        RecordingProxy<Mediator.ISender>.Create([]),
        new EmailLinkBaseUrl(host.Services.GetRequiredService<IHostEnvironment>(), Options.Create(new AppOptions())), host.SessionEnder));
}
