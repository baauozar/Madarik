using System.Globalization;
using Madarik.Application.Common.Interfaces;
using Madarik.Infrastructure.Caching;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Models.Account;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// /account/login says how many attempts are left and how long a pause lasts (the owner asked for it: a bare "wrong email
/// or password" said nothing about the lockout coming). It still does not reveal that an email is registered: an unknown
/// email is counted and paused the same way as a real account, and an unconfirmed account looks like any wrong sign-in,
/// whatever password is typed. The pause is the site's own counter: a stranger's wrong passwords never lock the account in
/// Identity, which would keep its owner out from every browser.
/// </summary>
public sealed class LoginEnumerationTests
{
    private const string Password = "Right-Pass-2026!";

    [Fact]
    public async Task EachWrongPassword_SaysHowManyAttemptsAreLeft()
    {
        var (host, controller, _) = await ArrangeAsync(emailConfirmed: true);
        // The culture set by ArrangeAsync reaches the test; a machine in en-US hid it when it did not, a Linux runner did not.
        Assert.Equal("en", CultureInfo.CurrentUICulture.Name);

        var messages = new List<string?>();
        for (var i = 0; i < 4; i++)
            messages.Add(await LoginErrorAsync(controller, host.User.Email!, "guessing-123"));

        Assert.Equal(
            ["Wrong email or password. 4 attempts left, then sign-in pauses for 15 minutes.",
             "Wrong email or password. 3 attempts left, then sign-in pauses for 15 minutes.",
             "Wrong email or password. 2 attempts left, then sign-in pauses for 15 minutes.",
             "Wrong email or password. 1 attempt left, then sign-in pauses for 15 minutes."],
            messages);
    }

    [Fact]
    public async Task TheFifthWrongPassword_PausesTheAddress_AndSaysForHowLong()
    {
        var (host, controller, clock) = await ArrangeAsync(emailConfirmed: true);
        for (var i = 0; i < 4; i++)
            await LoginErrorAsync(controller, host.User.Email!, "guessing-123");

        Assert.Equal("Too many wrong attempts. Sign-in is paused. Try again in 15 minutes.",
            await LoginErrorAsync(controller, host.User.Email!, "guessing-123"));
        // The address is paused; the account itself is not locked in Identity, so a known browser still gets in.
        Assert.False(await host.Users.IsLockedOutAsync(host.User));
        Assert.Equal(0, await host.Users.GetAccessFailedCountAsync(host.User));

        // Even the right password waits, and the minutes count down.
        clock.Advance(TimeSpan.FromMinutes(13));
        Assert.Equal("Too many wrong attempts. Sign-in is paused. Try again in 2 minutes.",
            await LoginErrorAsync(controller, host.User.Email!, Password));
    }

    [Fact]
    public async Task AnUnknownEmail_GetsTheSameCountdown_AndTheSamePause()
    {
        var (host, controller, _) = await ArrangeAsync(emailConfirmed: true);

        var real = new List<string?>();
        var unknown = new List<string?>();
        for (var i = 0; i < 6; i++)
        {
            real.Add(await LoginErrorAsync(controller, host.User.Email!, "guessing-123"));
            unknown.Add(await LoginErrorAsync(controller, "nobody@test.local", "guessing-123"));
        }

        Assert.Equal(real, unknown);
    }

    [Fact]
    public async Task OldFailures_DoNotShortenANewWindow()
    {
        var (host, controller, clock) = await ArrangeAsync(emailConfirmed: true);
        for (var i = 0; i < 3; i++)
            await LoginErrorAsync(controller, host.User.Email!, "guessing-123");

        clock.Advance(TimeSpan.FromMinutes(16));

        Assert.Equal("Wrong email or password. 4 attempts left, then sign-in pauses for 15 minutes.",
            await LoginErrorAsync(controller, host.User.Email!, "guessing-123"));
    }

    [Fact]
    public async Task UnconfirmedEmail_WithAWrongPassword_LooksLikeAnyWrongLogin()
    {
        var (host, controller, _) = await ArrangeAsync(emailConfirmed: false);

        var unconfirmed = await LoginErrorAsync(controller, host.User.Email!, "guessing-123");
        var unknown = await LoginErrorAsync(controller, "nobody@test.local", "guessing-123");

        Assert.Equal(unknown, unconfirmed);
    }

    [Fact]
    public async Task UnconfirmedEmail_WithTheRightPassword_LooksLikeAnyWrongLogin()
    {
        // Anyone can sign up with an address they do not own and so choose its password. A "not confirmed" answer to that
        // password told them the address had no confirmed account (sign up, then sign in); a confirmed one said "wrong".
        var (host, controller, _) = await ArrangeAsync(emailConfirmed: false);

        var unconfirmed = await LoginErrorAsync(controller, host.User.Email!, Password);
        var unknown = await LoginErrorAsync(controller, "nobody@test.local", Password);

        Assert.Equal(unknown, unconfirmed);
    }

    [Fact]
    public async Task UnconfirmedAccount_Attempts_CountTowardThePause()
    {
        var (host, controller, _) = await ArrangeAsync(emailConfirmed: false);
        for (var i = 0; i < 5; i++)
            await LoginErrorAsync(controller, host.User.Email!, "guessing-123");

        // Paused: the right password gets the same pause as any other.
        Assert.Equal("Too many wrong attempts. Sign-in is paused. Try again in 15 minutes.",
            await LoginErrorAsync(controller, host.User.Email!, Password));
    }

    [Fact]
    public async Task APausedEmail_StaysPaused_EvenWhenIdentityForgotItsLock()
    {
        var (host, controller, _) = await ArrangeAsync(emailConfirmed: true);
        for (var i = 0; i < 5; i++)
            await LoginErrorAsync(controller, host.User.Email!, "guessing-123");
        _ = await host.Users.SetLockoutEndDateAsync(host.User, null);

        // An unknown email would still be paused here; a registered one must not get a password check instead.
        Assert.Equal("Too many wrong attempts. Sign-in is paused. Try again in 15 minutes.",
            await LoginErrorAsync(controller, host.User.Email!, Password));
    }

    [Fact]
    public async Task ASuccessfulSignIn_StartsTheCountAgain()
    {
        var (host, controller, _) = await ArrangeAsync(emailConfirmed: true);
        for (var i = 0; i < 3; i++)
            await LoginErrorAsync(controller, host.User.Email!, "guessing-123");

        controller.ModelState.Clear();
        await controller.Login(new LoginViewModel { Email = host.User.Email!, Password = Password }, CancellationToken.None);

        Assert.Equal("Wrong email or password. 4 attempts left, then sign-in pauses for 15 minutes.",
            await LoginErrorAsync(controller, host.User.Email!, "guessing-123"));
    }

    [Fact]
    public async Task OtherSpellingsOfTheEmail_CountTowardTheSameAccount_AndLockIt()
    {
        var (host, controller, _) = await ArrangeAsync(emailConfirmed: true);
        var email = host.User.Email!;
        string[] spellings =
        [
            FullWidth(email[0]) + email[1..],
            email + "\uFEFF",
            "\u200B" + email,
            email[..1] + FullWidth(email[1]) + email[2..],
            email.ToUpperInvariant(),
        ];

        var messages = new List<string?>();
        foreach (var spelling in spellings)
            messages.Add(await LoginErrorAsync(controller, spelling, "guessing-123"));

        Assert.Equal("Wrong email or password. 1 attempt left, then sign-in pauses for 15 minutes.", messages[3]);
        Assert.Equal("Too many wrong attempts. Sign-in is paused. Try again in 15 minutes.", messages[4]);
    }

    [Fact]
    public async Task AnUnreachableStore_NeverLiftsIdentitysLockout()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var clock = TestClock.New();
        var host = await IdentityTestHost.CreateAsync(Password, emailConfirmed: true, signedIn: false, clock: clock);
        var broken = new DistributedSignInAttemptCounter(new UnreachableCache(), clock, NullLogger<DistributedSignInAttemptCounter>.Instance, TestEmailKeys.Instance);
        var controller = host.Attach(new AccountController(RecordingProxy<IActivityLogger>.Create(), host.Users, host.SignIn, broken, host.SessionEnder, TestKnownDevices.New(clock), TestEmailKeys.Instance, TestHumanCheck.SignInOff()));

        for (var i = 0; i < 5; i++)
            await LoginErrorAsync(controller, host.User.Email!, "guessing-123");

        Assert.True(await host.Users.IsLockedOutAsync(host.User));
        controller.ModelState.Clear();
        var right = await controller.Login(new LoginViewModel { Email = host.User.Email!, Password = Password }, CancellationToken.None);
        Assert.IsType<ViewResult>(right);   // still refused: no sign-in while Identity's lock holds
    }

    [Fact]
    public async Task AnAdministratorsLock_AnswersLikeAnUnknownEmail()
    {
        var (host, controller, _) = await ArrangeAsync(emailConfirmed: true);
        _ = await host.Users.SetLockoutEndDateAsync(host.User, DateTimeOffset.MaxValue);

        var locked = await LoginErrorAsync(controller, host.User.Email!, Password);
        var unknown = await LoginErrorAsync(controller, "nobody@test.local", Password);

        Assert.Equal(unknown, locked);
        Assert.Equal("Wrong email or password. 4 attempts left, then sign-in pauses for 15 minutes.", locked);
    }

    /// <summary>
    /// F1: the attempt that locks a real account has already checked its hash; a dummy hash on top made it twice as slow
    /// as the same attempt on an unknown email. Every refusal costs exactly one hash check, whatever the address.
    /// </summary>
    [Fact]
    public async Task EveryRefusal_CostsOneHashCheck_TheLockingAttemptIncluded()
    {
        var (host, controller, _) = await ArrangeAsync(emailConfirmed: true);
        var hashes = new CountingHasher(host.Users.PasswordHasher);
        host.Users.PasswordHasher = hashes;

        var perAttempt = new List<int>();
        async Task TryAsync(string email)
        {
            var before = hashes.Checks;
            await LoginErrorAsync(controller, email, "guessing-123");
            perAttempt.Add(hashes.Checks - before);
        }

        for (var i = 0; i < 5; i++)
            await TryAsync(host.User.Email!);   // the fifth pauses the address
        await TryAsync(host.User.Email!);       // already paused
        for (var i = 0; i < 6; i++)
            await TryAsync("nobody@test.local");   // an unknown email: five counted, then paused

        Assert.All(perAttempt, n => Assert.Equal(1, n));
    }

    private sealed class CountingHasher(Microsoft.AspNetCore.Identity.IPasswordHasher<Madarik.Infrastructure.Identity.ApplicationUser> inner)
        : Microsoft.AspNetCore.Identity.IPasswordHasher<Madarik.Infrastructure.Identity.ApplicationUser>
    {
        public int Checks { get; private set; }

        public string HashPassword(Madarik.Infrastructure.Identity.ApplicationUser user, string password) => inner.HashPassword(user, password);

        public Microsoft.AspNetCore.Identity.PasswordVerificationResult VerifyHashedPassword(
            Madarik.Infrastructure.Identity.ApplicationUser user, string hashedPassword, string providedPassword)
        {
            Checks++;
            return inner.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }

    private static string FullWidth(char c) => char.IsAsciiLetterLower(c) ? ((char)(c + 0xFEE0)).ToString() : c.ToString();

    /// <summary>A store that is down: every call throws, as Redis does when it cannot be reached.</summary>
    private sealed class UnreachableCache : IDistributedCache
    {
        public byte[]? Get(string key) => throw new InvalidOperationException("down");
        public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => throw new InvalidOperationException("down");
        public void Refresh(string key) => throw new InvalidOperationException("down");
        public Task RefreshAsync(string key, CancellationToken token = default) => throw new InvalidOperationException("down");
        public void Remove(string key) => throw new InvalidOperationException("down");
        public Task RemoveAsync(string key, CancellationToken token = default) => throw new InvalidOperationException("down");
        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => throw new InvalidOperationException("down");
        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) => throw new InvalidOperationException("down");
    }

    private static async Task<string?> LoginErrorAsync(AccountController controller, string email, string password)
    {
        controller.ModelState.Clear();
        var result = await controller.Login(new LoginViewModel { Email = email, Password = password }, CancellationToken.None);
        Assert.IsType<ViewResult>(result);
        return controller.ModelState[string.Empty]?.Errors.Single().ErrorMessage;
    }

    // Not async on purpose: a culture set inside an async method is undone when it returns to the caller (the culture
    // lives in the ExecutionContext), so the test body would run in the machine's culture.
    private static Task<(IdentityTestHost Host, AccountController Controller, FakeTimeProvider Clock)> ArrangeAsync(bool emailConfirmed)
    {
        // Real texts from resx (the invariant culture returns the key name, so it cannot tell the messages apart).
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        return CreateControllerAsync(emailConfirmed);
    }

    private static async Task<(IdentityTestHost Host, AccountController Controller, FakeTimeProvider Clock)> CreateControllerAsync(bool emailConfirmed)
    {
        var clock = TestClock.New();
        var host = await IdentityTestHost.CreateAsync(Password, emailConfirmed, signedIn: false, clock: clock);
        var attempts = SignInAttemptsFor.New(clock);
        var controller = host.Attach(new AccountController(RecordingProxy<IActivityLogger>.Create(), host.Users, host.SignIn, attempts, host.SessionEnder, TestKnownDevices.New(clock), TestEmailKeys.Instance, TestHumanCheck.SignInOff()));
        return (host, controller, clock);
    }
}
