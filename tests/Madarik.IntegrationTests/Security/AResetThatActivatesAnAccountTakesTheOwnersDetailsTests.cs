using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Features.Account;
using Madarik.Infrastructure.Identity;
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
/// SEC-04: anyone can sign up with another person's address. When the mailbox's owner activates that account with a reset
/// link, the form asks for their own name and the age and terms checkbox: the first registrant's are never kept, and the
/// account never ends up without a name or a consent time. Only the holder of a live link learns that the account was
/// never activated.
/// </summary>
public sealed class AResetThatActivatesAnAccountTakesTheOwnersDetailsTests
{
    private const string SquatterPassword = "Squatter-Pass-2026!";
    private const string NewPassword = "Owner-Pass-2026!";

    private static async Task<(IdentityTestHost Host, IdentityRegistrationService Identity)> SquattedAccountAsync()
    {
        var host = await IdentityTestHost.CreateAsync(SquatterPassword, emailConfirmed: false, signedIn: false);
        host.User.FullNameEn = "Squatter";
        host.User.FullNameAr = "دخيل";
        host.User.TermsAcceptedAtUtc = TestClock.NowUtc.AddDays(-1);
        Assert.True((await host.Users.UpdateAsync(host.User)).Succeeded);
        return (host, host.Registration());
    }

    private static void AssertSquatterKept(ApplicationUser user)
    {
        Assert.False(user.EmailConfirmed);
        Assert.Equal("Squatter", user.FullNameEn);
        Assert.Equal("دخيل", user.FullNameAr);
        Assert.Equal(TestClock.NowUtc.AddDays(-1), user.TermsAcceptedAtUtc);
    }

    // ═══════════ The account store ═══════════

    [Fact]
    public async Task AnActivatingReset_StoresTheOwnersNameAndConsent_InsteadOfTheSquatters()
    {
        var (host, identity) = await SquattedAccountAsync();
        var code = (await identity.CreatePasswordResetCodeAsync(host.User.Id))!;
        var consentAt = TestClock.NowUtc.AddMinutes(5);

        var result = await identity.ResetPasswordAsync(host.User.Id, code, NewPassword, new AccountOwnerDetails("Real Owner", "Real Owner", consentAt));

        Assert.True(result.Succeeded);
        var stored = await host.StoredAsync();
        Assert.True(stored.EmailConfirmed);
        Assert.Equal("Real Owner", stored.FullNameEn);
        Assert.Equal("Real Owner", stored.FullNameAr);
        Assert.Equal(consentAt, stored.TermsAcceptedAtUtc);
        Assert.True(await host.Users.CheckPasswordAsync(stored, NewPassword));
    }

    [Fact]
    public async Task AnActivatingResetWithoutTheOwnersDetails_IsRefused_AndSavesNothing()
    {
        var (host, identity) = await SquattedAccountAsync();
        var code = (await identity.CreatePasswordResetCodeAsync(host.User.Id))!;

        var result = await identity.ResetPasswordAsync(host.User.Id, code, NewPassword);

        Assert.False(result.Succeeded);
        Assert.True(result.NeedsOwnerDetails);
        AssertSquatterKept(await host.StoredAsync());
        Assert.True(await host.Users.CheckPasswordAsync(await host.StoredAsync(), SquatterPassword));
    }

    /// <summary>Without the mailed link the refusal is the plain invalid-link one: it never says the account was never activated.</summary>
    [Fact]
    public async Task AMadeUpCode_WithoutDetails_IsAnInvalidLink_NotAQuestionForDetails()
    {
        var (host, identity) = await SquattedAccountAsync();

        var result = await identity.ResetPasswordAsync(host.User.Id, "made-up", NewPassword);

        Assert.False(result.Succeeded);
        Assert.False(result.NeedsOwnerDetails);
        Assert.Equal(["Invalid token."], result.Errors);
    }

    [Fact]
    public async Task ARefusedActivation_PutsTheSquattersDataBack_InTheStoreAndTheTrackedCopy()
    {
        var (host, identity) = await SquattedAccountAsync();
        var owner = new AccountOwnerDetails("Real Owner", "Real Owner", TestClock.NowUtc);

        Assert.False((await identity.ResetPasswordAsync(host.User.Id, "made-up", NewPassword, owner)).Succeeded);
        AssertSquatterKept(await host.StoredAsync());
        AssertSquatterKept(host.User);

        // A live code with a password the rules refuse: Identity saves nothing, and the copy goes back too.
        var code = (await identity.CreatePasswordResetCodeAsync(host.User.Id))!;
        Assert.False((await identity.ResetPasswordAsync(host.User.Id, code, "short", owner)).Succeeded);
        AssertSquatterKept(await host.StoredAsync());
        AssertSquatterKept(host.User);
    }

    [Fact]
    public async Task OnlyALiveLinkOfAnAccountNeverActivated_AsksForTheOwnersDetails()
    {
        var (host, identity) = await SquattedAccountAsync();
        var code = (await identity.CreatePasswordResetCodeAsync(host.User.Id))!;
        var email = host.User.Email!;

        Assert.True(await identity.IsResetCodeForUnactivatedAccountAsync(email, code));
        Assert.False(await identity.IsResetCodeForUnactivatedAccountAsync(email, "made-up"));
        Assert.False(await identity.IsResetCodeForUnactivatedAccountAsync(email, "bWFkZS11cA"));   // valid Base64Url, not a code
        Assert.False(await identity.IsResetCodeForUnactivatedAccountAsync("nobody@test.local", code));

        host.User.EmailConfirmed = true;
        Assert.True((await host.Users.UpdateAsync(host.User)).Succeeded);
        var activatedCode = (await identity.CreatePasswordResetCodeAsync(host.User.Id))!;
        Assert.False(await identity.IsResetCodeForUnactivatedAccountAsync(email, activatedCode));
    }

    // ═══════════ Command, validator and query ═══════════

    [Fact]
    public async Task TheHandler_StampsTheConsentWithTheSiteClock_AndStoresOneNameForBothLanguages()
    {
        var identity = new FakeIdentityRegistration();
        await identity.CreateStudentAsync("o@academy.test", "p", "Squatter", "دخيل", TestClock.NowUtc.AddDays(-1));
        var userId = identity.Users["o@academy.test"].User.UserId;
        var handler = new ResetPasswordCommandHandler(identity, new RecordingAudit(), new RecordingSessionCutoffs(), new NoLiveSessions(),
            TestClock.New(), SignInAttemptsFor.New(TestClock.New()), UnlimitedThrottle.Instance);

        var result = await handler.Handle(new ResetPasswordCommand("o@academy.test", "RESET-CODE", NewPassword)
        {
            FullName = "  Real Owner ",
            AcceptedTerms = true
        }, default);

        Assert.True(result.Succeeded);
        Assert.Equal(new AccountOwnerDetails("Real Owner", "Real Owner", TestClock.NowUtc), identity.Owners[userId]);
    }

    [Fact]
    public async Task TheHandler_WithoutDetails_LeavesAnAccountNeverActivatedAsItWas_AndLogsNothing()
    {
        var identity = new FakeIdentityRegistration();
        await identity.CreateStudentAsync("o@academy.test", "p", "Squatter", "دخيل", TestClock.NowUtc);
        var audit = new RecordingAudit();
        var sessions = new RecordingSessionCutoffs();
        var handler = new ResetPasswordCommandHandler(identity, audit, sessions, new NoLiveSessions(), TestClock.New(), SignInAttemptsFor.New(TestClock.New()), UnlimitedThrottle.Instance);

        var result = await handler.Handle(new ResetPasswordCommand("o@academy.test", "RESET-CODE", NewPassword), default);

        Assert.True(result.NeedsOwnerDetails);
        Assert.False(identity.Users["o@academy.test"].Confirmed);
        Assert.Empty(audit.Actions);
        Assert.Empty(sessions.Ended);
    }

    [Theory]
    [InlineData("A", true, "FullName")]
    [InlineData("", true, "FullName")]
    [InlineData("Real Owner", false, "AcceptTerms")]
    public void TheOwnersDetails_FollowTheSignUpRules_UnderTheFormsFieldNames(string name, bool acceptedTerms, string field)
    {
        var validation = new ResetPasswordCommandValidator().Validate(new ResetPasswordCommand("o@academy.test", "code", NewPassword)
        {
            FullName = name,
            AcceptedTerms = acceptedTerms
        });

        Assert.Contains(validation.Errors, e => e.PropertyName == field);
    }

    [Fact]
    public void AnOrdinaryReset_NeedsNoName()
        => Assert.True(new ResetPasswordCommandValidator().Validate(new ResetPasswordCommand("o@academy.test", "code", NewPassword)).IsValid);

    [Theory]
    [InlineData("", "RESET-CODE")]
    [InlineData("o@academy.test", "")]
    public async Task TheLinkQuery_LooksNothingUp_ForAnEmptyAddressOrCode(string email, string code)
    {
        var identity = new FakeIdentityRegistration();
        await identity.CreateStudentAsync("o@academy.test", "p", "O", "و", TestClock.NowUtc);

        Assert.False(await new ResetLinkActivatesAccountQueryHandler(identity).Handle(new ResetLinkActivatesAccountQuery(email, code), default));
        Assert.True(await new ResetLinkActivatesAccountQueryHandler(identity).Handle(new ResetLinkActivatesAccountQuery("o@academy.test", "RESET-CODE"), default));
    }

    [Fact]
    public async Task TheLinkQuery_IgnoresAnOverlongCode()
    {
        var identity = new FakeIdentityRegistration();
        await identity.CreateStudentAsync("o@academy.test", "p", "O", "و", TestClock.NowUtc);

        Assert.False(await new ResetLinkActivatesAccountQueryHandler(identity)
            .Handle(new ResetLinkActivatesAccountQuery("o@academy.test", new string('x', 2049)), default));
    }

    // ═══════════ The controller ═══════════

    private static ResetPasswordViewModel Form(string? fullName = null, bool acceptTerms = false) => new()
    {
        Email = "o@academy.test",
        Token = "RESET-CODE",
        NewPassword = NewPassword,
        ConfirmNewPassword = NewPassword,
        FullName = fullName,
        AcceptTerms = acceptTerms
    };

    private static async Task<(PasswordResetController Controller, List<object> Sent)> ControllerAsync(bool linkActivates)
    {
        var host = await IdentityTestHost.CreateAsync(SquatterPassword, signedIn: false);
        var sent = new List<object>();
        var sender = RecordingProxy<Mediator.ISender>.Create(sent, request => request switch
        {
            ResetLinkActivatesAccountQuery => linkActivates,
            ResetPasswordCommand => IdentityOperationResult.Success("user-id"),
            _ => null
        });
        var controller = host.Attach(new PasswordResetController(
            sender,
            new EmailLinkBaseUrl(host.Services.GetRequiredService<IHostEnvironment>(), Options.Create(new AppOptions())),
            host.Users,
            TestKnownDevices.New(TestClock.New())));
        return (controller, sent);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheResetPage_AsksForTheDetails_ExactlyWhenTheLinkActivatesTheAccount(bool linkActivates)
    {
        var (controller, sent) = await ControllerAsync(linkActivates);

        var view = Assert.IsType<ViewResult>(await controller.ResetPassword("o@academy.test", "RESET-CODE", CancellationToken.None));

        Assert.Equal(linkActivates, Assert.IsType<ResetPasswordViewModel>(view.Model).NeedsOwnerDetails);
        Assert.Equal(new ResetLinkActivatesAccountQuery("o@academy.test", "RESET-CODE"), Assert.Single(sent));
    }

    [Fact]
    public async Task AnActivatingPostWithoutTheDetails_IsSentBackToTheForm_WithoutAResetCommand()
    {
        var (controller, sent) = await ControllerAsync(linkActivates: true);

        var view = Assert.IsType<ViewResult>(await controller.ResetPassword(Form(), CancellationToken.None));

        Assert.True(Assert.IsType<ResetPasswordViewModel>(view.Model).NeedsOwnerDetails);
        Assert.True(controller.ModelState.ContainsKey(nameof(ResetPasswordViewModel.FullName)));
        Assert.True(controller.ModelState.ContainsKey(nameof(ResetPasswordViewModel.AcceptTerms)));
        Assert.Empty(sent.OfType<ResetPasswordCommand>());
    }

    [Fact]
    public async Task AnActivatingPostWithTheDetails_SendsThemToTheCommand()
    {
        var (controller, sent) = await ControllerAsync(linkActivates: true);

        await controller.ResetPassword(Form("Real Owner", acceptTerms: true), CancellationToken.None);

        var command = Assert.Single(sent.OfType<ResetPasswordCommand>());
        Assert.Equal(("Real Owner", true), (command.FullName, command.AcceptedTerms));
    }

    /// <summary>The page decides from the link, never from the post: details posted for an ordinary reset are dropped.</summary>
    [Fact]
    public async Task AnOrdinaryReset_IgnoresPostedDetails()
    {
        var (controller, sent) = await ControllerAsync(linkActivates: false);
        controller.ModelState.AddModelError(nameof(ResetPasswordViewModel.FullName), "too short");   // as the binder would for "A"

        await controller.ResetPassword(Form("A", acceptTerms: false), CancellationToken.None);

        var command = Assert.Single(sent.OfType<ResetPasswordCommand>());
        Assert.Null(command.FullName);
        Assert.False(command.AcceptedTerms);
    }
}
