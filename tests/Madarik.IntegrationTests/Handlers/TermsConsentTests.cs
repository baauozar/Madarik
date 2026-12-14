using Madarik.Application.Common.Options;
using Madarik.Application.Features.Account;
using Madarik.Domain.Constants;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Models.Account;
using Madarik.WebUI.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// Sign-up asks once: "I am 18 or older and accept the Terms and Privacy". Without it no account is created (form,
/// command); with it the account keeps the moment of consent from the injected clock.
/// </summary>
public sealed class TermsConsentTests
{
    private const string Password = "Consent-Pass-2026!";

    private static RegisterViewModel Form(bool acceptTerms) => new()
    {
        FullName = "Sara Ali",
        Email = "sara@example.com",
        Password = Password,
        ConfirmPassword = Password,
        AcceptTerms = acceptTerms
    };

    [Fact]
    public async Task RegisterWithoutConsent_Fails_AndSendsNoCommand()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        var sent = new List<object>();
        var controller = host.Attach(new RegistrationController(
            RecordingProxy<Mediator.ISender>.Create(sent),
            new EmailLinkBaseUrl(host.Services.GetRequiredService<IHostEnvironment>(), Options.Create(new AppOptions())),
            RecordingProxy<IWebHostEnvironment>.Create()));

        var result = await controller.Register(Form(acceptTerms: false), CancellationToken.None);

        Assert.IsType<ViewResult>(result);
        Assert.True(controller.ModelState.ContainsKey(nameof(RegisterViewModel.AcceptTerms)));
        Assert.Empty(sent);
    }

    [Fact]
    public void RegisterWithoutConsent_IsRejectedByTheCommandValidator()
    {
        var validation = new RegisterAccountCommandValidator().Validate(
            new RegisterAccountCommand("sara@example.com", Password, "Sara", null, null, "https://academy.test", AcceptedTerms: false));

        Assert.Contains(validation.Errors, e => e.ErrorCode == "AccountRegister_AcceptTermsRequired");
    }

    [Fact]
    public async Task RegisterWithConsent_SendsTheConsentToTheCommand()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        var sent = new List<object>();
        var controller = host.Attach(new RegistrationController(
            RecordingProxy<Mediator.ISender>.Create(sent, _ => new RegisterAccountResult(true, "sara@example.com", false, [])),
            new EmailLinkBaseUrl(host.Services.GetRequiredService<IHostEnvironment>(), Options.Create(new AppOptions())),
            RecordingProxy<IWebHostEnvironment>.Create()));

        await controller.Register(Form(acceptTerms: true), CancellationToken.None);

        Assert.True(Assert.Single(sent.OfType<RegisterAccountCommand>()).AcceptedTerms);
    }

    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("2001:db8:1:2:aaaa:bbbb:cccc:dddd", "2001:db8:1:2::/64")]   // one device usually owns a whole /64
    public async Task SignUp_IsCappedPerNetwork_ByTheSamePartitionAsTheRateLimiter(string remoteIp, string expectedNetwork)
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        host.Http.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(remoteIp);
        var sent = new List<object>();
        var controller = host.Attach(new RegistrationController(
            RecordingProxy<Mediator.ISender>.Create(sent, _ => new RegisterAccountResult(true, "sara@example.com", false, [])),
            new EmailLinkBaseUrl(host.Services.GetRequiredService<IHostEnvironment>(), Options.Create(new AppOptions())),
            RecordingProxy<IWebHostEnvironment>.Create()));

        await controller.Register(Form(acceptTerms: true), CancellationToken.None);

        Assert.Equal(expectedNetwork, Assert.Single(sent.OfType<RegisterAccountCommand>()).ClientNetwork);
    }

    private static async Task<IdentityTestHost> HostWithStudentRoleAsync()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        await host.Services.GetRequiredService<RoleManager<IdentityRole>>().CreateAsync(new IdentityRole(AppRoles.Student));
        return host;
    }

    [Fact]
    public async Task RegisterWithConsent_StoresTheConsentTimeOnTheAccount()
    {
        var host = await HostWithStudentRoleAsync();
        var service = host.Registration();
        var acceptedAt = TestClock.NowUtc.AddMinutes(-1);

        var created = await service.CreateStudentAsync("new@example.com", Password, "New", "جديد", acceptedAt);

        Assert.True(created.Succeeded);
        var user = await host.Users.FindByIdAsync(created.UserId!);
        Assert.Equal(acceptedAt, user!.TermsAcceptedAtUtc);
    }

    [Fact]
    public async Task RegisterHandler_TakesTheConsentTimeFromTheClock()
    {
        var host = await HostWithStudentRoleAsync();
        var db = host.Services.GetRequiredService<Madarik.Infrastructure.Persistence.AppDbContext>();
        var clock = TestClock.New();
        var handler = new RegisterAccountCommandHandler(
            host.Registration(clock), db, RecordingProxy<Madarik.Application.Common.Interfaces.IActivityLogger>.Create(),
            BlankUserDirectory.Instance, UnlimitedThrottle.Instance, clock, Signups.Open, NullLogger<RegisterAccountCommandHandler>.Instance, TestNetworkKeys.Instance, TestEmailKeys.Instance);

        var result = await handler.Handle(
            new RegisterAccountCommand("fresh@example.com", Password, "Fresh", null, null, "https://academy.test", AcceptedTerms: true), default);

        Assert.True(result.Succeeded);
        var user = await host.Users.FindByEmailAsync("fresh@example.com");
        Assert.Equal(TestClock.NowUtc, user!.TermsAcceptedAtUtc);
    }
}
