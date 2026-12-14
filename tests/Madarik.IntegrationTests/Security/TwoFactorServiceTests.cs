using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// The two-factor rules themselves, without the security page (TwoFactorSetupTests covers them through the controller):
/// every wrong code counts toward the lockout, and nothing changes when the account is not in the right state.
/// </summary>
public sealed class TwoFactorServiceTests
{
    private const string Password = "Current-Pass-2026!";

    private static async Task<ApplicationUser> ReloadAsync(IdentityTestHost host) => (await host.Users.FindByIdAsync(host.User.Id))!;

    [Fact]
    public async Task StartingASetup_WhileTwoFactorIsOn_ChecksNoPassword_AndCreatesNoKey()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        await host.Users.SetTwoFactorEnabledAsync(host.User, true);

        var setup = await TestTwoFactor.Service(host).StartSetupAsync(await ReloadAsync(host), "not-the-password", CancellationToken.None);

        Assert.Equal(TwoFactorOutcome.AlreadyInThatState, setup.Outcome);
        Assert.Null(setup.Key);
        var user = await ReloadAsync(host);
        Assert.Equal(0, await host.Users.GetAccessFailedCountAsync(user));
        Assert.Null(await host.Users.GetAuthenticatorKeyAsync(user));
    }

    [Fact]
    public async Task AWrongPasswordAtSetup_IsReportedAsWrong_UntilTheAccountLocks()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        var service = TestTwoFactor.Service(host);

        Assert.Equal(TwoFactorOutcome.WrongPassword, (await service.StartSetupAsync(host.User, "not-the-password", CancellationToken.None)).Outcome);
        for (var i = 0; i < 3; i++)
            await service.StartSetupAsync(host.User, "not-the-password", CancellationToken.None);

        Assert.Equal(TwoFactorOutcome.LockedOut, (await service.StartSetupAsync(host.User, "not-the-password", CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task NewRecoveryCodes_NeedTwoFactorOn()
    {
        var host = await IdentityTestHost.CreateAsync(Password);

        var result = await TestTwoFactor.Service(host).RegenerateRecoveryCodesAsync(host.User, "123456", CancellationToken.None);

        Assert.Equal(TwoFactorOutcome.InvalidCode, result.Outcome);
        Assert.Empty(result.RecoveryCodes);
        Assert.Equal(0, await host.Users.CountRecoveryCodesAsync(await ReloadAsync(host)));
    }

    [Fact]
    public async Task AWrongCodeForNewRecoveryCodes_CountsTowardLockout_AndKeepsTheOldCodes()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        await AuthenticatorKeys.CreatePendingAsync(host.Users, host.User, TimeProvider.System.GetUtcNow());
        await host.Users.SetTwoFactorEnabledAsync(host.User, true);
        await host.Users.GenerateNewTwoFactorRecoveryCodesAsync(host.User, 3);

        var result = await TestTwoFactor.Service(host).RegenerateRecoveryCodesAsync(await ReloadAsync(host), "000000", CancellationToken.None);

        Assert.Equal(TwoFactorOutcome.InvalidCode, result.Outcome);
        var user = await ReloadAsync(host);
        Assert.Equal(1, await host.Users.GetAccessFailedCountAsync(user));
        Assert.Equal(3, await host.Users.CountRecoveryCodesAsync(user));
    }

    [Fact]
    public async Task NewRecoveryCodes_WithACurrentAppCode_ReplaceTheOldOnes()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        var key = await AuthenticatorKeys.CreatePendingAsync(host.Users, host.User, TimeProvider.System.GetUtcNow());
        await host.Users.SetTwoFactorEnabledAsync(host.User, true);
        var old = (await host.Users.GenerateNewTwoFactorRecoveryCodesAsync(host.User, 3))!.ToList();

        var result = await TestTwoFactor.Service(host).RegenerateRecoveryCodesAsync(await ReloadAsync(host), Totp.Code(key), CancellationToken.None);

        Assert.Equal(TwoFactorOutcome.Done, result.Outcome);
        Assert.Equal(TwoFactorService.RecoveryCodeCount, result.RecoveryCodes.Length);
        Assert.False((await host.Users.RedeemTwoFactorRecoveryCodeAsync(await ReloadAsync(host), old[0])).Succeeded);
    }

    [Fact]
    public async Task ConfirmingWithAnAppCode_CountsAWrongCodeTowardLockout()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        var key = await AuthenticatorKeys.CreatePendingAsync(host.Users, host.User, TimeProvider.System.GetUtcNow());
        await host.Users.SetTwoFactorEnabledAsync(host.User, true);
        var service = TestTwoFactor.Service(host);

        Assert.False(await service.ConfirmWithAuthenticatorCodeAsync(host.User, "000000"));
        Assert.Equal(1, await host.Users.GetAccessFailedCountAsync(await ReloadAsync(host)));

        // Typed with the spaces and dashes the app shows between digit groups.
        var code = Totp.Code(key);
        Assert.True(await service.ConfirmWithAuthenticatorCodeAsync(await ReloadAsync(host), $"{code[..3]} - {code[3..]}"));
    }

    [Theory]
    [InlineData("123 456", "123456")]
    [InlineData("123-456", "123456")]
    [InlineData(" 123456 ", "123456")]
    [InlineData(null, "")]
    public void AppCodes_LoseTheSpacesAndDashesPeopleType(string? typed, string expected)
        => Assert.Equal(expected, TwoFactorService.NormalizeAppCode(typed));
}
