using System.Globalization;
using System.Net;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Infrastructure.Caching;
using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Models.Account;
using Madarik.WebUI.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// The sign-in gate of the human check: after 3 failures of 5 for the address
/// (or this browser's known-device entry), or 10 failed sign-ins from the caller's network in 15 minutes, a post needs a
/// passed check. Without one it is answered before any attempt seat is taken or any password tested, at one hash of
/// cost, and the answer is the same for a registered and an unknown address. A passed check skips no counter.
/// </summary>
public sealed class SignInAsksForTheHumanCheckAfterFailedAttemptsTests
{
    private const string Password = "Right-Pass-2026!";
    private const string Wrong = "guessing-123";
    private const string Unknown = "nobody@test.local";

    private static readonly Dictionary<string, string> En =
        RepoPaths.LoadResx("SharedResource.en.resx").GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.First().Value);

    [Fact]
    public async Task TwoFailures_TheThirdPostNeedsNoCheck()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var site = await Arrange();
        var email = site.Host.User.Email!;

        await site.PostAsync(email, Wrong);
        await site.PostAsync(email, Wrong);
        var third = await site.PostAsync(email, Wrong);

        Assert.Equal("Wrong email or password. 2 attempts left, then sign-in pauses for 15 minutes.", third.Message);
        Assert.Empty(site.Verifier.Calls);
    }

    [Fact]
    public async Task TheWidgetShows_AfterTheThirdFailure_NotBefore()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var site = await Arrange();
        var email = site.Host.User.Email!;

        var shown = new List<bool>();
        for (var i = 0; i < 3; i++)
            shown.Add((await site.PostAsync(email, Wrong)).ShowsWidget);

        Assert.Equal([false, false, true], shown);
    }

    [Fact]
    public async Task ThreeFailures_APostWithoutTheCheck_IsRefused_BeforeAnySeatOrPassword()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var site = await Arrange();
        var email = site.Host.User.Email!;
        for (var i = 0; i < 3; i++)
            await site.PostAsync(email, Wrong);
        var hashes = new CountingHasher(site.Host.Users.PasswordHasher);
        site.Host.Users.PasswordHasher = hashes;

        var refused = await site.PostAsync(email, Password);   // the right password, no check

        Assert.IsType<ViewResult>(refused.Result);
        Assert.Equal(En["HumanCheck_Refused"], refused.Message);
        Assert.True(refused.ShowsWidget);
        Assert.Equal(1, hashes.Checks);                                         // the timing cost only: no password tested
        Assert.Equal(3, (await site.Attempts.GetAsync(SignInAttemptKeys.Email(email)))!.Value.Failures);   // no seat taken
    }

    [Fact]
    public async Task AtTheThreshold_ARegisteredAndAnUnknownAddress_GetTheSameAnswers()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var site = await Arrange();

        async Task<List<(string?, bool)>> AnswersFor(string email)
        {
            var answers = new List<(string?, bool)>();
            for (var i = 0; i < 4; i++)
            {
                var post = await site.PostAsync(email, Wrong);
                answers.Add((post.Message, post.ShowsWidget));
            }
            return answers;
        }

        var registered = await AnswersFor(site.Host.User.Email!);
        var unknown = await AnswersFor(Unknown);

        Assert.Equal(registered, unknown);
        Assert.Equal((En["HumanCheck_Refused"], true), registered[3]);
    }

    [Fact]
    public async Task APassedCheck_LetsThePasswordBeTested_AndCountsTheAttemptAsUsual()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var site = await Arrange();
        var email = site.Host.User.Email!;
        for (var i = 0; i < 3; i++)
            await site.PostAsync(email, Wrong);

        var fourth = await site.PostAsync(email, Wrong, token: "solved");
        Assert.Equal("Wrong email or password. 1 attempt left, then sign-in pauses for 15 minutes.", fourth.Message);
        Assert.Equal((SignInHumanCheck.Action, "solved"), (site.Verifier.Calls[^1].Action, site.Verifier.Calls[^1].Token));

        var right = await site.PostAsync(email, Password, token: "solved-again");
        Assert.IsNotType<ViewResult>(right.Result);
    }

    [Fact]
    public async Task ARefusedToken_IsRefusedLikeAMissingOne()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var site = await Arrange();
        var email = site.Host.User.Email!;
        for (var i = 0; i < 3; i++)
            await site.PostAsync(email, Wrong);
        site.Verifier.Answer = HumanCheckOutcome.Refused;

        var post = await site.PostAsync(email, Password, token: "forged");

        Assert.Equal(En["HumanCheck_Refused"], post.Message);
        Assert.Equal(3, (await site.Attempts.GetAsync(SignInAttemptKeys.Email(email)))!.Value.Failures);
    }

    [Fact]
    public async Task APausedAddress_IsToldHowLongThePauseLasts()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var site = await Arrange();
        var email = site.Host.User.Email!;
        for (var i = 0; i < 5; i++)
            await site.PostAsync(email, Wrong, token: "solved-" + i);

        var paused = await site.PostAsync(email, Password);

        Assert.Equal("Too many wrong attempts. Sign-in is paused. Try again in 15 minutes.", paused.Message);
    }

    [Fact]
    public async Task NineFailuresFromANetwork_NeedNoCheck_TheTenthMakesItRequired()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var site = await Arrange();
        site.From("203.0.113.7");

        // One failure per address, so the address signal never turns on.
        for (var i = 0; i < 9; i++)
            await site.PostAsync($"guess-{i}@test.local", Wrong);

        var tenth = await site.PostAsync("guess-9@test.local", Wrong);
        Assert.Equal("Wrong email or password. 4 attempts left, then sign-in pauses for 15 minutes.", tenth.Message);
        Assert.Empty(site.Verifier.Calls);
        Assert.True(tenth.ShowsWidget);

        var eleventh = await site.PostAsync("guess-10@test.local", Wrong);
        Assert.Equal(En["HumanCheck_Refused"], eleventh.Message);

        // Another network is not affected, and the network's count ends with its window.
        site.From("198.51.100.20");
        Assert.NotEqual(En["HumanCheck_Refused"], (await site.PostAsync("guess-11@test.local", Wrong)).Message);
        site.From("203.0.113.7");
        site.Clock.Advance(SignInHumanCheck.NetworkWindow + TimeSpan.FromSeconds(1));
        Assert.NotEqual(En["HumanCheck_Refused"], (await site.PostAsync("guess-12@test.local", Wrong)).Message);
    }

    [Fact]
    public async Task TheNetworkOfAnIpv6Address_IsItsSlash64()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var site = await Arrange();
        site.From("2001:db8:0:1::1");
        for (var i = 0; i < SignInHumanCheck.NetworkThreshold; i++)
            await site.PostAsync($"guess-{i}@test.local", Wrong);

        site.From("2001:db8:0:1:ffff:ffff:ffff:ffff");
        Assert.Equal(En["HumanCheck_Refused"], (await site.PostAsync("fresh@test.local", Wrong)).Message);

        site.From("2001:db8:0:2::1");
        Assert.NotEqual(En["HumanCheck_Refused"], (await site.PostAsync("fresh-2@test.local", Wrong)).Message);
    }

    [Fact]
    public async Task WhileTheCounterStoresAreDown_NoCheckIsRequired_AndItIsLogged()
    {
        var clock = TestClock.New();
        var down = new UnreachableCache();
        var attempts = new DistributedSignInAttemptCounter(down, clock, NullLogger<DistributedSignInAttemptCounter>.Instance, TestEmailKeys.Instance);
        var throttle = new DistributedRequestThrottle(down, clock, NullLogger<DistributedRequestThrottle>.Instance);
        var logger = new RecordingLogger<SignInHumanCheck>();
        var check = new SignInHumanCheck(
            TestHumanCheck.Gate(new FakeHumanCheckVerifier(), throttle), attempts, throttle, TestNetworkKeys.Instance, logger);

        for (var i = 0; i < SignInHumanCheck.NetworkThreshold + 1; i++)
            await check.RecordFailureAsync(null, "203.0.113.7", CancellationToken.None);

        Assert.False(await check.IsRequiredAsync(SignInAttemptKeys.Email("learner@test.local"), "203.0.113.7", CancellationToken.None));
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("unreachable", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheCheckIsOff_NothingIsEverRequired()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var site = await Arrange(on: false);
        var email = site.Host.User.Email!;
        for (var i = 0; i < 4; i++)
            await site.PostAsync(email, Wrong);

        Assert.Equal("Wrong email or password. 1 attempt left, then sign-in pauses for 15 minutes.", site.LastMessage);
        Assert.Empty(site.Verifier.Calls);
    }

    private static async Task<LoginSite> Arrange(bool on = true)
    {
        var clock = TestClock.New();
        var host = await IdentityTestHost.CreateAsync(Password, emailConfirmed: true, signedIn: false, clock: clock);
        var attempts = SignInAttemptsFor.New(clock);
        var throttle = TestHumanCheck.Throttle(clock);
        var verifier = new FakeHumanCheckVerifier();
        var check = TestHumanCheck.SignIn(TestHumanCheck.Gate(verifier, throttle, on), attempts, throttle);
        var controller = host.Attach(new AccountController(RecordingProxy<IActivityLogger>.Create(), host.Users, host.SignIn,
            attempts, host.SessionEnder, TestKnownDevices.New(clock), TestEmailKeys.Instance, check));
        return new LoginSite(host, controller, attempts, verifier, clock);
    }

    private sealed record Post(IActionResult Result, string? Message, bool ShowsWidget);

    private sealed class LoginSite(
        IdentityTestHost host, AccountController controller, ISignInAttemptCounter attempts, FakeHumanCheckVerifier verifier, FakeTimeProvider clock)
    {
        public IdentityTestHost Host => host;
        public ISignInAttemptCounter Attempts => attempts;
        public FakeHumanCheckVerifier Verifier => verifier;
        public FakeTimeProvider Clock => clock;
        public string? LastMessage { get; private set; }

        public void From(string address) => host.Http.Connection.RemoteIpAddress = IPAddress.Parse(address);

        public async Task<Post> PostAsync(string email, string password, string? token = null)
        {
            controller.ModelState.Clear();
            controller.ViewData.Clear();
            host.Http.Request.Method = "POST";
            host.Http.Request.ContentType = "application/x-www-form-urlencoded";
            host.Http.Request.Form = new FormCollection(token is null
                ? []
                : new Dictionary<string, StringValues> { [HumanCheckGate.TokenField] = token });

            var result = await controller.Login(new LoginViewModel { Email = email, Password = password }, CancellationToken.None);
            LastMessage = controller.ModelState[string.Empty]?.Errors.SingleOrDefault()?.ErrorMessage;
            return new Post(result, LastMessage, controller.ViewData[AccountController.ShowHumanCheckKey] is true);
        }
    }

    private sealed class CountingHasher(IPasswordHasher<ApplicationUser> inner) : IPasswordHasher<ApplicationUser>
    {
        public int Checks { get; private set; }

        public string HashPassword(ApplicationUser user, string password) => inner.HashPassword(user, password);

        public PasswordVerificationResult VerifyHashedPassword(ApplicationUser user, string hashedPassword, string providedPassword)
        {
            Checks++;
            return inner.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }
}
