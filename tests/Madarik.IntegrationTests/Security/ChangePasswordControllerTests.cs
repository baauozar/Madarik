using System.ComponentModel.DataAnnotations;
using Madarik.Application.Features.Account;
using Madarik.Domain.Constants;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Models.Account;
using Madarik.WebUI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// /account/security/password through real Identity (InMemory): a wrong current password counts toward lockout and no email is sent,
/// and the right one changes the password and sends the alert email.
/// </summary>
public sealed class ChangePasswordControllerTests
{
    private const string CurrentPassword = "Current-Pass-2026!";
    private const string NewPassword = "Brand-New-Pass-2026!";

    [Fact]
    public async Task WrongCurrentPassword_CountsTowardLockout_ShowsAnError_AndSendsNoEmail()
    {
        var (host, controller, sent) = await ArrangeAsync();

        var result = await controller.ChangePassword(Form("not-the-password", NewPassword), CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("error", controller.TempData[MadarikControllerBase.ToastTypeKey]);
        var reloaded = await host.Users.FindByIdAsync(host.User.Id);
        Assert.Equal(1, await host.Users.GetAccessFailedCountAsync(reloaded!));
        Assert.True(await host.Users.CheckPasswordAsync(reloaded!, CurrentPassword));
        Assert.Empty(sent);
    }

    [Fact]
    public async Task CorrectCurrentPassword_ChangesThePassword_AndSendsTheNoticeEmail()
    {
        var (host, controller, sent) = await ArrangeAsync();

        var result = await controller.ChangePassword(Form(CurrentPassword, NewPassword), CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("success", controller.TempData[MadarikControllerBase.ToastTypeKey]);
        var reloaded = await host.Users.FindByIdAsync(host.User.Id);
        Assert.True(await host.Users.CheckPasswordAsync(reloaded!, NewPassword));
        Assert.Single(sent.OfType<NotifyPasswordChangedCommand>());
    }

    /// <summary>
    /// F8/F29: a new password used to rotate only the security stamp, so a copied cookie lived until the next stamp check
    /// and an open hub WebSocket never met one. The change now ends every other session at once, with its sockets.
    /// </summary>
    [Fact]
    public async Task ChangingThePassword_EndsTheOtherSessions_AndTheirLiveConnections()
    {
        var (host, controller, _) = await ArrangeAsync();

        await controller.ChangePassword(Form(CurrentPassword, NewPassword), CancellationToken.None);

        var cutoff = Assert.Single(host.Cutoffs.Ended);
        Assert.Equal((host.User.Id, Madarik.Application.Common.Interfaces.SessionEndReason.SignedOutEverywhere), (cutoff.UserId, cutoff.Reason));
        Assert.Equal([host.User.Id], host.LiveSessions.Ended);
    }

    /// <summary>F12: a confirmed email change ends every session of the account and its live connections, this one included.</summary>
    [Fact]
    public async Task ConfirmingAnEmailChange_EndsEverySession_ButARefusedLinkEndsNone()
    {
        var host = await IdentityTestHost.CreateAsync(CurrentPassword);
        var linkWorks = false;
        var controller = host.Attach(new AccountSecurityController(
            host.Users, host.SignIn, TestTwoFactor.Service(host),
            RecordingProxy<Mediator.ISender>.Create(respond: m => m is ConfirmEmailChangeCommand ? linkWorks : null),
            new EmailLinkBaseUrl(host.Services.GetRequiredService<IHostEnvironment>(),
                Options.Create(new Madarik.Application.Common.Options.AppOptions())), host.SessionEnder));

        await controller.ConfirmEmailChangePost(host.User.Id, "new@test.local", "bad-code", CancellationToken.None);
        Assert.Empty(host.Cutoffs.Ended);
        Assert.Empty(host.LiveSessions.Ended);

        linkWorks = true;
        await controller.ConfirmEmailChangePost(host.User.Id, "new@test.local", "good-code", CancellationToken.None);
        var cutoff = Assert.Single(host.Cutoffs.Ended);
        Assert.Equal((host.User.Id, Madarik.Application.Common.Interfaces.SessionEndReason.SignedOutEverywhere), (cutoff.UserId, cutoff.Reason));
        Assert.Equal([host.User.Id], host.LiveSessions.Ended);
    }

    [Fact]
    public async Task AWrongCurrentPassword_EndsNoSession()
    {
        var (host, controller, _) = await ArrangeAsync();

        await controller.ChangePassword(Form("not-the-password", NewPassword), CancellationToken.None);

        Assert.Empty(host.Cutoffs.Ended);
        Assert.Empty(host.LiveSessions.Ended);
    }

    [Fact]
    public async Task AMistypedConfirmation_IsRefused_BeforeThePasswordIsChecked()
    {
        var (host, controller, sent) = await ArrangeAsync();
        var form = Form(CurrentPassword, NewPassword, confirm: NewPassword + "x");

        var problems = new List<ValidationResult>();
        Assert.False(Validator.TryValidateObject(form, new ValidationContext(form), problems, validateAllProperties: true));
        Assert.Contains(problems, p => p.MemberNames.Contains(nameof(ChangePasswordViewModel.ConfirmNewPassword)));

        controller.ModelState.AddModelError(nameof(ChangePasswordViewModel.ConfirmNewPassword), "mismatch");   // as model binding does
        var result = await controller.ChangePassword(form, CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("error", controller.TempData[MadarikControllerBase.ToastTypeKey]);
        var reloaded = await host.Users.FindByIdAsync(host.User.Id);
        Assert.True(await host.Users.CheckPasswordAsync(reloaded!, CurrentPassword));
        Assert.Equal(0, await host.Users.GetAccessFailedCountAsync(reloaded!));   // not a failed sign-in
        Assert.Empty(sent);
    }

    [Fact]
    public async Task TheRenderedForm_AsksForTheConfirmation_WithThePasswordMinimum()
    {
        await using var site = new SignedInSite();
        using var browser = site.Browser(await site.CreateUserAsync(), AppRoles.Student);

        var html = await browser.GetStringAsync("/account/security");

        foreach (var field in new[] { "NewPassword", "ConfirmNewPassword" })
            Assert.Matches($"<input[^>]*name=\"{field}\"[^>]*minlength=\"{PasswordRules.MinLength}\"", html);
        Assert.Equal(PasswordRules.MinLength, typeof(ChangePasswordViewModel).GetProperty(nameof(ChangePasswordViewModel.NewPassword))!
            .GetCustomAttributes(typeof(StringLengthAttribute), false).Cast<StringLengthAttribute>().Single().MinimumLength);
    }

    private static ChangePasswordViewModel Form(string current, string next, string? confirm = null)
        => new() { CurrentPassword = current, NewPassword = next, ConfirmNewPassword = confirm ?? next };

    private static async Task<(IdentityTestHost Host, AccountSecurityController Controller, List<object> Sent)> ArrangeAsync()
    {
        var host = await IdentityTestHost.CreateAsync(CurrentPassword);
        var sent = new List<object>();
        var controller = host.Attach(new AccountSecurityController(
            host.Users,
            host.SignIn,
            TestTwoFactor.Service(host),
            RecordingProxy<Mediator.ISender>.Create(sent),
            new EmailLinkBaseUrl(host.Services.GetRequiredService<IHostEnvironment>(),
                Options.Create(new Madarik.Application.Common.Options.AppOptions())), host.SessionEnder));
        return (host, controller, sent);
    }
}
