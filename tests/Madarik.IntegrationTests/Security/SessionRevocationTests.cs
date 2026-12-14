using System.Security.Claims;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Infrastructure;
using Madarik.Infrastructure.Security;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// A session ends when it started before the user's cutoff. The old "revoked until" list kicked a user who signed in
/// again after a role removal, and showed "account locked" to someone who only lost a role.
/// </summary>
public sealed class SessionRevocationTests
{
    private const string UserId = "u1";

    private static ClaimsPrincipal SignedIn(DateTimeOffset? startedAt, string userId = UserId)
    {
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId)], IdentityConstants.ApplicationScheme);
        var principal = new ClaimsPrincipal(identity);
        if (startedAt is { } start)
            SessionStartClaim.StampIfMissing(principal, start);
        return principal;
    }

    /// <summary>The site's real Identity and cookie configuration (nothing connects to the database).</summary>
    private static ServiceProvider SiteIdentity(TimeProvider? clock = null)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = "Server=unused;Database=unused" })
            .Build();
        var services = new ServiceCollection().AddLogging();
        if (clock is not null)
            services.AddSingleton(clock);   // before AddInfrastructureServices, whose TryAdd keeps it
        services.AddInfrastructureServices(config);
        return services.BuildServiceProvider();
    }

    private sealed class RecordingAuthentication : IAuthenticationService
    {
        public List<string?> SignedOut { get; } = [];
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) => Task.FromResult(AuthenticateResult.NoResult());
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
        {
            SignedOut.Add(scheme);
            return Task.CompletedTask;
        }
    }

    private sealed record Outcome(bool ReachedNext, int Status, string? Location, bool SignedOut, string? SavedReason);

    /// <summary>TempData as one browser keeps it: what a response saves, the next request loads.</summary>
    private sealed class BrowserTempData : ITempDataProvider, ITempDataDictionaryFactory
    {
        public IDictionary<string, object> Saved { get; private set; } = new Dictionary<string, object>();
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>(Saved);
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) => Saved = new Dictionary<string, object>(values);
        public ITempDataDictionary GetTempData(HttpContext context) => new TempDataDictionary(context, this);
    }

    private static async Task<Outcome> RunMiddlewareAsync(IActiveUserSessionTracker tracker, ClaimsPrincipal user, string path, BrowserTempData? tempData = null)
    {
        tempData ??= new BrowserTempData();
        var auth = new RecordingAuthentication();
        var http = new DefaultHttpContext
        {
            User = user,
            RequestServices = new ServiceCollection().AddSingleton<IAuthenticationService>(auth).BuildServiceProvider()
        };
        http.Request.Path = path;
        var reached = false;
        var middleware = new ActiveSessionTrackingMiddleware(_ => { reached = true; return Task.CompletedTask; }, tracker, tempData);

        await middleware.InvokeAsync(http);

        return new Outcome(reached, http.Response.StatusCode, http.Response.Headers.Location.ToString(), auth.SignedOut.Count > 0,
            tempData.Saved.TryGetValue(ActiveSessionTrackingMiddleware.EndedReasonKey, out var reason) ? reason as string : null);
    }

    [Fact]
    public async Task SessionStartedBeforeCutoff_IsSignedOut_AndANewSignInIsNot()
    {
        var clock = TestClock.New();
        var tracker = TestSessions.Tracker(clock);
        var oldSession = SignedIn(clock.GetUtcNow());

        clock.Advance(TimeSpan.FromMinutes(5));
        tracker.EndSessionsStartedBefore(UserId, clock.GetUtcNow(), SessionEndReason.Locked);

        var kicked = await RunMiddlewareAsync(tracker, oldSession, "/student");
        Assert.False(kicked.ReachedNext);
        Assert.True(kicked.SignedOut);
        Assert.Equal("/account/login", kicked.Location);
        Assert.Equal("locked", kicked.SavedReason);

        clock.Advance(TimeSpan.FromSeconds(1));
        var fresh = await RunMiddlewareAsync(tracker, SignedIn(clock.GetUtcNow()), "/student");
        Assert.True(fresh.ReachedNext);
        Assert.False(fresh.SignedOut);
    }

    [Fact]
    public void ASessionStartedAtTheExactCutoffTick_Continues()
    {
        var cutoff = new SessionCutoff(TestClock.Start, SessionEndReason.Locked);

        Assert.False(cutoff.Ends(TestClock.Start));
        Assert.True(cutoff.Ends(TestClock.Start.AddTicks(-1)));
    }

    [Fact]
    public async Task RoleRemoval_ShowsRoleChangedMessage_NotLocked()
    {
        var clock = TestClock.New();
        var tracker = TestSessions.Tracker(clock);
        var session = SignedIn(clock.GetUtcNow());
        clock.Advance(TimeSpan.FromMinutes(1));

        tracker.EndSessionsStartedBefore(UserId, clock.GetUtcNow(), SessionEndReason.RolesChanged);
        var kicked = await RunMiddlewareAsync(tracker, session, "/instructor");

        Assert.Equal("/account/login", kicked.Location);
        Assert.Equal("roleschanged", kicked.SavedReason);
        Assert.Equal(SessionEndReason.RolesChanged, ActiveSessionTrackingMiddleware.ReasonFromText("roleschanged"));
    }

    [Theory]
    [InlineData("1")]
    [InlineData("99")]
    [InlineData(" locked")]
    [InlineData("")]
    [InlineData(null)]
    public void LoginReason_AcceptsOnlyKnownNames(string? value)
        => Assert.Null(ActiveSessionTrackingMiddleware.ReasonFromText(value));

    [Fact]
    public async Task CookieWithoutStartClaim_IsKickedOnlyWhenACutoffExists()
    {
        var clock = TestClock.New();
        var tracker = TestSessions.Tracker(clock);
        var preDeployCookie = SignedIn(startedAt: null);

        var beforeAnyKick = await RunMiddlewareAsync(tracker, preDeployCookie, "/student");
        Assert.True(beforeAnyKick.ReachedNext);

        tracker.EndSessionsStartedBefore(UserId, clock.GetUtcNow(), SessionEndReason.Deleted);
        var afterKick = await RunMiddlewareAsync(tracker, preDeployCookie, "/student");
        Assert.False(afterKick.ReachedNext);
        Assert.Equal("/account/login", afterKick.Location);
        Assert.Equal("deleted", afterKick.SavedReason);

        // Another user without the claim is not affected.
        Assert.True((await RunMiddlewareAsync(tracker, SignedIn(null, "u2"), "/student")).ReachedNext);
    }

    [Theory]
    [InlineData("/hubs/notifications/negotiate")]
    [InlineData("/hubs/coursechat")]
    public async Task KickedSession_GetsUnauthorizedOnHubNegotiate_NotARedirect(string path)
    {
        var clock = TestClock.New();
        var tracker = TestSessions.Tracker(clock);
        var session = SignedIn(clock.GetUtcNow());
        clock.Advance(TimeSpan.FromMinutes(1));
        tracker.EndSessionsStartedBefore(UserId, clock.GetUtcNow(), SessionEndReason.Locked);

        var outcome = await RunMiddlewareAsync(tracker, session, path);

        Assert.False(outcome.ReachedNext);
        Assert.Equal(StatusCodes.Status401Unauthorized, outcome.Status);
        Assert.Equal(string.Empty, outcome.Location);
        // The cookie stays for the page reload the browser script does on 401, which then shows the reason.
        Assert.False(outcome.SignedOut);
    }

    [Fact]
    public async Task HealthAndHubRequests_AreNotRecordedAsActivity()
    {
        var clock = TestClock.New();
        var tracker = TestSessions.Tracker(clock);
        var session = SignedIn(clock.GetUtcNow());

        await RunMiddlewareAsync(tracker, session, "/health/ready");
        await RunMiddlewareAsync(tracker, session, "/hubs/notifications");
        Assert.Empty(tracker.GetActiveSessions());

        await RunMiddlewareAsync(tracker, session, "/student");
        Assert.Single(tracker.GetActiveSessions());
    }

    [Fact]
    public void Cutoffs_KeepTheLatest_AndExpireAfterTheCookieLifetime()
    {
        var clock = TestClock.New();
        var store = TestSessions.Store(clock);
        var first = new SessionCutoff(clock.GetUtcNow().AddMinutes(-5), SessionEndReason.RolesChanged);
        var later = new SessionCutoff(clock.GetUtcNow(), SessionEndReason.Locked);

        store.Apply(UserId, later);
        store.Apply(UserId, first);   // an older message arriving late does not move the cutoff back
        Assert.Equal(later, store.Get(UserId.ToUpperInvariant()));

        clock.Advance(SessionCutoffStore.EntryLifetime + TimeSpan.FromSeconds(1));
        Assert.Null(store.Get(UserId));
        Assert.False(store.Apply(UserId, first));
    }

    [Fact]
    public void SigningIn_StampsTheStartTimeOnce()
    {
        var principal = SignedIn(TestClock.Start);
        SessionStartClaim.StampIfMissing(principal, TestClock.Start.AddHours(1));

        Assert.Equal(TestClock.Start, SessionStartClaim.Read(principal));
        Assert.Single(principal.FindAll(SessionStartClaim.Type));
    }

    [Fact]
    public async Task StampRefresh_KeepsTheSessionStartClaim()
    {
        // The site's own Identity configuration, so the test fails if the refresh hook is removed.
        await using var provider = SiteIdentity();
        var stampOptions = provider.GetRequiredService<IOptions<SecurityStampValidatorOptions>>().Value;
        Assert.NotNull(stampOptions.OnRefreshingPrincipal);

        var current = SignedIn(TestClock.Start);
        var rebuilt = SignedIn(startedAt: null);
        var context = new SecurityStampRefreshingPrincipalContext { CurrentPrincipal = current, NewPrincipal = rebuilt };

        await stampOptions.OnRefreshingPrincipal!(context);

        Assert.Equal(TestClock.Start, SessionStartClaim.Read(rebuilt));

        // A cookie from before the claim existed is not made "new" by a refresh.
        var legacyRebuilt = SignedIn(startedAt: null);
        await stampOptions.OnRefreshingPrincipal!(new SecurityStampRefreshingPrincipalContext { CurrentPrincipal = SignedIn(null), NewPrincipal = legacyRebuilt });
        Assert.Null(SessionStartClaim.Read(legacyRebuilt));
    }

    [Fact]
    public async Task TheSignInCookie_StampsTheSessionStart_FromTheInjectedClock()
    {
        await using var provider = SiteIdentity(TestClock.New());
        var cookie = provider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(IdentityConstants.ApplicationScheme);
        var principal = SignedIn(startedAt: null);
        var http = new DefaultHttpContext { RequestServices = provider };
        var scheme = new AuthenticationScheme(IdentityConstants.ApplicationScheme, null, typeof(CookieAuthenticationHandler));

        await cookie.Events.SigningIn(new CookieSigningInContext(http, scheme, cookie, principal, new AuthenticationProperties(), new CookieOptions()));

        Assert.Equal(TestClock.Start, SessionStartClaim.Read(principal));
    }

    private static async Task<ClaimsPrincipal> SignInThroughTheSiteCookieAsync(ClaimsPrincipal current, ClaimsPrincipal signingIn, TimeProvider clock, bool newSession = false)
    {
        await using var provider = SiteIdentity(clock);
        var cookie = provider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(IdentityConstants.ApplicationScheme);
        var http = new DefaultHttpContext { RequestServices = provider, User = current };
        if (newSession)
            Madarik.Infrastructure.Identity.SessionStartOnSignIn.StartNewSession(http);
        var scheme = new AuthenticationScheme(IdentityConstants.ApplicationScheme, null, typeof(CookieAuthenticationHandler));

        await cookie.Events.SigningIn(new CookieSigningInContext(http, scheme, cookie, signingIn, new AuthenticationProperties(), new CookieOptions()));
        return signingIn;
    }

    [Fact]
    public async Task RefreshingTheSameUsersCookie_KeepsTheSessionStart()
    {
        // RefreshSignInAsync (password change, 2FA on or off) used to stamp "now", so the refreshed session escaped a
        // cutoff written a moment earlier.
        var clock = TestClock.New();
        clock.Advance(TimeSpan.FromHours(1));

        var refreshed = await SignInThroughTheSiteCookieAsync(SignedIn(TestClock.Start), SignedIn(startedAt: null), clock);

        Assert.Equal(TestClock.Start, SessionStartClaim.Read(refreshed));
    }

    [Fact]
    public async Task SigningInAsSomeoneElse_OrAskingForANewSession_StampsNow()
    {
        var clock = TestClock.New();
        clock.Advance(TimeSpan.FromHours(1));

        var otherUser = await SignInThroughTheSiteCookieAsync(SignedIn(TestClock.Start, "u2"), SignedIn(startedAt: null), clock);
        var visitor = await SignInThroughTheSiteCookieAsync(new ClaimsPrincipal(new ClaimsIdentity()), SignedIn(startedAt: null), clock);
        var restarted = await SignInThroughTheSiteCookieAsync(SignedIn(TestClock.Start), SignedIn(startedAt: null), clock, newSession: true);

        Assert.Equal(clock.GetUtcNow(), SessionStartClaim.Read(otherUser));
        Assert.Equal(clock.GetUtcNow(), SessionStartClaim.Read(visitor));
        Assert.Equal(clock.GetUtcNow(), SessionStartClaim.Read(restarted));
        Assert.Single(restarted.FindAll(SessionStartClaim.Type));
    }

    // ─── the login page message ───

    private static async Task<(Madarik.WebUI.Controllers.AccountController Controller, IdentityTestHost Host)> LoginPageAsync()
    {
        var host = await IdentityTestHost.CreateAsync("Current-Pass-2026!", signedIn: false);
        var controller = host.Attach(new Madarik.WebUI.Controllers.AccountController(
            RecordingProxy<IActivityLogger>.Create(), host.Users, host.SignIn, SignInAttemptsFor.New(TimeProvider.System), host.SessionEnder, TestKnownDevices.New(), TestEmailKeys.Instance, TestHumanCheck.SignInOff()));
        return (controller, host);
    }

    [Fact]
    public async Task LoginPage_ShowsTheReason_FromTheMiddlewaresOneTimeFlag()
    {
        var (controller, host) = await LoginPageAsync();
        controller.TempData[ActiveSessionTrackingMiddleware.EndedReasonKey] = "locked";

        controller.Login(returnUrl: null);

        var message = Assert.Single(controller.ModelState[string.Empty]!.Errors).ErrorMessage;
        Assert.Equal(host.Localizer["Ctl_SiteAccount_YourSessionWasTerminatedBecauseYour"].Value, message);
    }

    [Fact]
    public async Task LoginPage_IgnoresAReasonInTheAddress()
    {
        // Anyone could send a link to the real login page saying "your account was locked".
        var (controller, host) = await LoginPageAsync();
        host.Http.Request.QueryString = new QueryString("?ended=locked");

        controller.Login(returnUrl: null);

        Assert.True(controller.ModelState.IsValid);
    }
}
