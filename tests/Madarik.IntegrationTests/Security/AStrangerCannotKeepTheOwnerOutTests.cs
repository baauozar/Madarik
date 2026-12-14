using System.Globalization;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Account;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Helpers;
using Madarik.WebUI.Models.Account;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// Anyone can send wrong passwords for an address and pause its sign-in, again each time the pause ends. A browser that
/// signed in to the account before (or reset its password) holds a known-device cookie and is counted on its own, so the
/// owner still gets in; a password reset also lifts the pause on the address.
/// </summary>
public sealed class AStrangerCannotKeepTheOwnerOutTests
{
    private const string Password = "Right-Pass-2026!";

    [Fact]
    public async Task TheOwnersKnownBrowser_SignsIn_WhileAStrangerKeepsTheAddressPaused()
    {
        var (host, controller, _) = await ArrangeAsync();
        var known = await SignInOnceAsync(host, controller);

        AsStranger(host);
        for (var i = 0; i < 6; i++)
            await LoginAsync(controller, host.User.Email!, "guessing-123");
        Assert.IsType<ViewResult>(await LoginAsync(controller, host.User.Email!, Password));   // the address is paused

        AsBrowser(host, known);
        Assert.IsNotType<ViewResult>(await LoginAsync(controller, host.User.Email!, Password));
    }

    [Fact]
    public async Task ANewPassword_VoidsEveryKnownBrowser()
    {
        var (host, controller, _) = await ArrangeAsync();
        var known = await SignInOnceAsync(host, controller);
        Assert.True((await host.Users.ChangePasswordAsync(host.User, Password, "Another-Pass-2027!")).Succeeded);

        AsStranger(host);
        for (var i = 0; i < 5; i++)
            await LoginAsync(controller, host.User.Email!, "guessing-123");

        AsBrowser(host, known);
        Assert.IsType<ViewResult>(await LoginAsync(controller, host.User.Email!, "Another-Pass-2027!"));   // counted on the paused address
    }

    [Fact]
    public async Task AKnownBrowserThatKeepsGuessing_IsPaused_AndLosesItsCookie()
    {
        var (host, controller, devices) = await ArrangeAsync();
        var known = await SignInOnceAsync(host, controller);

        AsBrowser(host, known);
        for (var i = 0; i < 5; i++)
            await LoginAsync(controller, host.User.Email!, "guessing-123");
        host.Http.Response.Headers.Remove("Set-Cookie");
        Assert.IsType<ViewResult>(await LoginAsync(controller, host.User.Email!, Password));

        var dropped = host.Http.Response.Headers.SetCookie.Single(h => h!.StartsWith(devices.Name + "=", StringComparison.Ordinal));
        Assert.Contains("expires=Thu, 01 Jan 1970", dropped, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AnotherAccountsCookie_DoesNotHelp()
    {
        var (host, controller, devices) = await ArrangeAsync();
        var other = new Madarik.Infrastructure.Identity.ApplicationUser { Id = "someone-else", PasswordHash = "x" };
        var http = new DefaultHttpContext();
        devices.Remember(http, other);
        var theirs = CookieOf(http, devices.Name);

        AsStranger(host);
        for (var i = 0; i < 5; i++)
            await LoginAsync(controller, host.User.Email!, "guessing-123");

        AsBrowser(host, theirs);
        Assert.IsType<ViewResult>(await LoginAsync(controller, host.User.Email!, Password));
    }

    [Fact]
    public async Task APasswordReset_LiftsThePauseOnTheAddress()
    {
        var identity = new FakeIdentityRegistration();
        await identity.CreateStudentAsync("r@academy.test", "p", "R", "ر", TestClock.NowUtc);
        identity.Users["r@academy.test"] = (identity.Users["r@academy.test"].User, true);
        var attempts = SignInAttemptsFor.New(TestClock.New());
        for (var i = 0; i < 5; i++)
            await attempts.TryReserveAsync(SignInAttemptKeys.Email("r@academy.test"));
        Assert.True((await attempts.GetAsync(SignInAttemptKeys.Email("r@academy.test")))!.Value.IsLocked);

        var handler = new ResetPasswordCommandHandler(identity, new RecordingAudit(), new RecordingSessionCutoffs(), new NoLiveSessions(), TestClock.New(), attempts, UnlimitedThrottle.Instance);
        Assert.True((await handler.Handle(new ResetPasswordCommand("r@academy.test", "RESET-CODE", "N3wPass!"), default)).Succeeded);

        Assert.True((await attempts.GetAsync(SignInAttemptKeys.Email("r@academy.test")))!.Value.IsFresh);
    }

    /// <summary>
    /// Whoever knows the password can send wrong codes and pause the owner's second-factor step. A reset from the mailbox
    /// makes that password useless, so it lifts this pause too.
    /// </summary>
    [Fact]
    public async Task PasswordReset_LiftsTheSecondFactorPause()
    {
        var identity = new FakeIdentityRegistration();
        await identity.CreateStudentAsync("r@academy.test", "p", "R", "ر", TestClock.NowUtc);
        identity.Users["r@academy.test"] = (identity.Users["r@academy.test"].User, true);
        var userId = identity.Users["r@academy.test"].User.UserId;
        var attempts = SignInAttemptsFor.New(TestClock.New());
        for (var i = 0; i < ISignInAttemptCounter.MaxAttempts; i++)
            await attempts.TryReserveAsync(SignInAttemptKeys.SecondFactor(userId));
        Assert.True((await attempts.GetAsync(SignInAttemptKeys.SecondFactor(userId)))!.Value.IsLocked);

        var handler = new ResetPasswordCommandHandler(identity, new RecordingAudit(), new RecordingSessionCutoffs(), new NoLiveSessions(), TestClock.New(), attempts, UnlimitedThrottle.Instance);
        Assert.True((await handler.Handle(new ResetPasswordCommand("r@academy.test", "RESET-CODE", "N3wPass!"), default)).Succeeded);

        Assert.True((await attempts.GetAsync(SignInAttemptKeys.SecondFactor(userId)))!.Value.IsFresh);
    }

    /// <summary>
    /// SEC-09: a mailbox holder can reset every few minutes. Each reset lifting the second-factor pause gave a fresh set of
    /// code guesses per reset; it lifts it at most once per lockout period, while the address pause still lifts each time.
    /// </summary>
    [Fact]
    public async Task ASecondResetInsideTheLockoutPeriod_LeavesTheSecondFactorPauseInPlace()
    {
        var identity = new FakeIdentityRegistration();
        await identity.CreateStudentAsync("r@academy.test", "p", "R", "ر", TestClock.NowUtc);
        identity.Users["r@academy.test"] = (identity.Users["r@academy.test"].User, true);
        var userId = identity.Users["r@academy.test"].User.UserId;
        var clock = TestClock.New();
        var attempts = SignInAttemptsFor.New(clock);
        var throttle = new Madarik.Infrastructure.Caching.DistributedRequestThrottle(
            new Microsoft.Extensions.Caching.Distributed.MemoryDistributedCache(
                Microsoft.Extensions.Options.Options.Create(new Microsoft.Extensions.Caching.Memory.MemoryDistributedCacheOptions())),
            clock, Microsoft.Extensions.Logging.Abstractions.NullLogger<Madarik.Infrastructure.Caching.DistributedRequestThrottle>.Instance);
        var handler = new ResetPasswordCommandHandler(identity, new RecordingAudit(), new RecordingSessionCutoffs(), new NoLiveSessions(), clock, attempts, throttle);

        async Task PauseAsync(SignInAttemptKey key)
        {
            for (var i = 0; i < ISignInAttemptCounter.MaxAttempts; i++)
                await attempts.TryReserveAsync(key);
            Assert.True((await attempts.GetAsync(key))!.Value.IsLocked);
        }

        await PauseAsync(SignInAttemptKeys.SecondFactor(userId));
        Assert.True((await handler.Handle(new ResetPasswordCommand("r@academy.test", "RESET-CODE", "N3wPass!"), default)).Succeeded);
        Assert.True((await attempts.GetAsync(SignInAttemptKeys.SecondFactor(userId)))!.Value.IsFresh);

        await PauseAsync(SignInAttemptKeys.SecondFactor(userId));
        await PauseAsync(SignInAttemptKeys.Email("r@academy.test"));
        Assert.True((await handler.Handle(new ResetPasswordCommand("r@academy.test", "RESET-CODE", "N3wPass!"), default)).Succeeded);

        Assert.True((await attempts.GetAsync(SignInAttemptKeys.SecondFactor(userId)))!.Value.IsLocked);
        Assert.True((await attempts.GetAsync(SignInAttemptKeys.Email("r@academy.test")))!.Value.IsFresh);
    }

    /// <summary>
    /// SEC-09: the once-per-lockout seat failed open, so while its store was down every reset lifted the second-factor
    /// pause again. It is taken fail-closed now: the reset still succeeds and lifts the address pause, the code-step pause
    /// stays until it ends on its own.
    /// </summary>
    [Fact]
    public async Task AResetWhileTheThrottleStoreIsDown_LeavesTheSecondFactorPauseInPlace()
    {
        var identity = new FakeIdentityRegistration();
        await identity.CreateStudentAsync("r@academy.test", "p", "R", "ر", TestClock.NowUtc);
        identity.Users["r@academy.test"] = (identity.Users["r@academy.test"].User, true);
        var userId = identity.Users["r@academy.test"].User.UserId;
        var clock = TestClock.New();
        var attempts = SignInAttemptsFor.New(clock);
        var throttle = new Madarik.Infrastructure.Caching.DistributedRequestThrottle(new UnreachableCache(), clock,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Madarik.Infrastructure.Caching.DistributedRequestThrottle>.Instance);
        for (var i = 0; i < ISignInAttemptCounter.MaxAttempts; i++)
        {
            await attempts.TryReserveAsync(SignInAttemptKeys.SecondFactor(userId));
            await attempts.TryReserveAsync(SignInAttemptKeys.Email("r@academy.test"));
        }

        var handler = new ResetPasswordCommandHandler(identity, new RecordingAudit(), new RecordingSessionCutoffs(), new NoLiveSessions(), clock, attempts, throttle);
        Assert.True((await handler.Handle(new ResetPasswordCommand("r@academy.test", "RESET-CODE", "N3wPass!"), default)).Succeeded);

        Assert.True((await attempts.GetAsync(SignInAttemptKeys.SecondFactor(userId)))!.Value.IsLocked);
        Assert.True((await attempts.GetAsync(SignInAttemptKeys.Email("r@academy.test")))!.Value.IsFresh);
    }

    /// <summary>
    /// The account keys and a typed address went through the same hash and stayed apart only because a typed address
    /// needs an "@". Each key now names its kind first, so a typed string that spells an account key is still an address.
    /// </summary>
    [Theory]
    [InlineData("second-factor:{0}")]
    [InlineData("security-check:{0}")]
    [InlineData("known-device:{0}")]
    [InlineData("SECOND-FACTOR:{0}")]
    public async Task TypedAddressCannotShareACounterWithAccountKeys(string spelling)
    {
        const string id = "acc@unt-1";   // an id holding "@", so the typed text would pass as an address
        var attempts = SignInAttemptsFor.New(TestClock.New());
        foreach (var key in new[] { SignInAttemptKeys.SecondFactor(id), SignInAttemptKeys.SecurityCheck(id), SignInAttemptKeys.KnownDevice(id) })
        {
            for (var i = 0; i < ISignInAttemptCounter.MaxAttempts; i++)
                await attempts.TryReserveAsync(key);
            Assert.True((await attempts.GetAsync(key))!.Value.IsLocked);
        }

        var typed = SignInAttemptKeys.Email(string.Format(CultureInfo.InvariantCulture, spelling, id));

        Assert.True((await attempts.GetAsync(typed))!.Value.IsFresh);
        Assert.True((await attempts.TryReserveAsync(typed)).Granted);
        Assert.NotEqual(SignInAttemptKeys.SecondFactor(id), typed);
    }

    [Fact]
    public async Task AnAddressThatMatchesNoAccount_IsLogged_WithoutItsText()
    {
        // A password typed into the email field passes as an address when it holds one "@": the log kept almost all of it.
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var clock = TestClock.New();
        var host = await IdentityTestHost.CreateAsync(Password, signedIn: false, clock: clock);
        var log = new CapturingLog();
        var controller = host.Attach(new AccountController(log, host.Users, host.SignIn, SignInAttemptsFor.New(clock),
            host.SessionEnder, TestKnownDevices.New(clock), TestEmailKeys.Instance, TestHumanCheck.SignInOff()));

        await LoginAsync(controller, "Sa@rah-Secret-99.com", "anything-123");

        var actor = Assert.Single(log.Actors);
        Assert.StartsWith("key:", actor);
        Assert.DoesNotContain("rah-Secret", actor, StringComparison.Ordinal);
        Assert.DoesNotContain("@", actor, StringComparison.Ordinal);
    }

    private static async Task<string> SignInOnceAsync(IdentityTestHost host, AccountController controller)
    {
        Assert.IsNotType<ViewResult>(await LoginAsync(controller, host.User.Email!, Password));
        return CookieOf(host.Http, KnownDeviceCookie.DevelopmentName);
    }

    /// <summary>"name=value" of the last Set-Cookie for the name.</summary>
    private static string CookieOf(HttpContext http, string name)
    {
        var header = http.Response.Headers.SetCookie.Last(h => h!.StartsWith(name + "=", StringComparison.Ordinal))!;
        return header[..header.IndexOf(';')];
    }

    private static void AsStranger(IdentityTestHost host) => host.Http.Request.Headers.Remove("Cookie");

    private static void AsBrowser(IdentityTestHost host, string cookie) => host.Http.Request.Headers.Cookie = cookie;

    private static async Task<IActionResult> LoginAsync(AccountController controller, string email, string password)
    {
        controller.ModelState.Clear();
        return await controller.Login(new LoginViewModel { Email = email, Password = password }, CancellationToken.None);
    }

    private static async Task<(IdentityTestHost Host, AccountController Controller, KnownDeviceCookie Devices)> ArrangeAsync()
    {
        var clock = TestClock.New();
        var host = await IdentityTestHost.CreateAsync(Password, signedIn: false, clock: clock);
        var devices = TestKnownDevices.New(clock);
        var controller = host.Attach(new AccountController(RecordingProxy<IActivityLogger>.Create(), host.Users, host.SignIn,
            SignInAttemptsFor.New(clock), host.SessionEnder, devices, TestEmailKeys.Instance, TestHumanCheck.SignInOff()));
        return (host, controller, devices);
    }

    private sealed class UnreachableCache : Microsoft.Extensions.Caching.Distributed.IDistributedCache
    {
        private static InvalidOperationException Down() => new("No connection is active/available to service this operation.");
        public byte[]? Get(string key) => throw Down();
        public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => throw Down();
        public void Set(string key, byte[] value, Microsoft.Extensions.Caching.Distributed.DistributedCacheEntryOptions options) => throw Down();
        public Task SetAsync(string key, byte[] value, Microsoft.Extensions.Caching.Distributed.DistributedCacheEntryOptions options, CancellationToken token = default) => throw Down();
        public void Refresh(string key) => throw Down();
        public Task RefreshAsync(string key, CancellationToken token = default) => throw Down();
        public void Remove(string key) => throw Down();
        public Task RemoveAsync(string key, CancellationToken token = default) => throw Down();
    }

    private sealed class CapturingLog : IActivityLogger
    {
        public List<string> Actors { get; } = [];

        public Task LogAsync(string action, string targetEntity, string targetId, string details, CancellationToken ct = default, string? actorUserId = null, string? actorEmail = null)
        {
            Actors.Add(actorEmail ?? string.Empty);
            return Task.CompletedTask;
        }

        public Task StageAsync(string action, string targetEntity, string targetId, string details, CancellationToken ct = default, string? actorUserId = null, string? actorEmail = null)
            => LogAsync(action, targetEntity, targetId, details, ct, actorUserId, actorEmail);
    }
}
