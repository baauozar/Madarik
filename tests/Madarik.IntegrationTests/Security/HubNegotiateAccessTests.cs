using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Madarik.Domain.Constants;
using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// The whole site (environment "Testing", so staff 2FA is enforced) with a header-based sign-in. Before the fix a staff
/// account without 2FA connected, was aborted at once, and the browser reconnected forever; now negotiate answers 403
/// (no redirect) and the browser can stop. The database is EF InMemory.
/// </summary>
public sealed class HubNegotiateAccessTests(HubNegotiateAccessTests.Site site) : IClassFixture<HubNegotiateAccessTests.Site>
{
    private const string UserHeader = "X-Test-User";
    private const string RoleHeader = "X-Test-Role";
    private const string MfaHeader = "X-Test-Mfa";

    public sealed class Site : TestSite
    {
        protected override bool KeepsNonDatabaseJobs => true;

        // Only who the user is comes from the header; challenge and forbid stay with the real sign-in cookie,
        // so its hub responses (401/403 instead of a redirect) are part of the test.
        protected override void ConfigureServices(IServiceCollection services)
        {
            services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, HeaderSignIn>("Test", _ => { });
            services.PostConfigure<AuthenticationOptions>(o => o.DefaultAuthenticateScheme = "Test");
        }

        public async Task<string> CreateUserAsync(bool twoFactor)
        {
            using var scope = Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var email = $"{Guid.NewGuid():N}@test.local";
            var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, TwoFactorEnabled = twoFactor };
            var created = await users.CreateAsync(user);
            Assert.True(created.Succeeded, string.Join(" ", created.Errors.Select(e => e.Description)));
            return user.Id;
        }
    }

    private sealed class HeaderSignIn(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(UserHeader, out var userId))
                return Task.FromResult(AuthenticateResult.NoResult());

            List<Claim> claims = [new(ClaimTypes.NameIdentifier, userId.ToString()), new(ClaimTypes.Role, Request.Headers[RoleHeader].ToString())];
            if (Request.Headers.ContainsKey(MfaHeader))
                claims.Add(new Claim("amr", "mfa"));
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }

    private static async Task<HttpResponseMessage> NegotiateAsync(HttpClient client, string hub, string? userId, string? role, bool mfa = false)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/hubs/{hub}/negotiate?negotiateVersion=1");
        if (userId is not null)
        {
            request.Headers.Add(UserHeader, userId);
            request.Headers.Add(RoleHeader, role);
            if (mfa)
                request.Headers.Add(MfaHeader, "1");
        }
        return await client.SendAsync(request);
    }

    [Theory]
    [InlineData("notifications")]
    [InlineData("coursechat")]
    public async Task StaffWithoutTwoFactor_IsForbiddenAtHubNegotiate(string hub)
    {
        using var client = site.Visitor();
        var instructor = await site.CreateUserAsync(twoFactor: false);
        var admin = await site.CreateUserAsync(twoFactor: false);

        var asInstructor = await NegotiateAsync(client, hub, instructor, AppRoles.Instructor);
        var asAdmin = await NegotiateAsync(client, hub, admin, AppRoles.Admin);

        Assert.Equal(HttpStatusCode.Forbidden, asInstructor.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, asAdmin.StatusCode);
        Assert.Null(asInstructor.Headers.Location);
    }

    [Theory]
    [InlineData("notifications")]
    [InlineData("coursechat")]
    public async Task StudentAndStaffWithTwoFactor_NegotiateAHubConnection(string hub)
    {
        using var client = site.Visitor();
        var student = await site.CreateUserAsync(twoFactor: false);
        var staffWithTwoFactor = await site.CreateUserAsync(twoFactor: true);

        Assert.Equal(HttpStatusCode.OK, (await NegotiateAsync(client, hub, student, AppRoles.Student)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await NegotiateAsync(client, hub, staffWithTwoFactor, AppRoles.Instructor)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await NegotiateAsync(client, hub, staffWithTwoFactor, AppRoles.Admin, mfa: true)).StatusCode);
    }

    [Theory]
    [InlineData("notifications")]
    [InlineData("coursechat")]
    public async Task StaffWhoseCookieSaysMfa_ButWhoseAccountHasNoTwoFactor_IsForbiddenAtHubNegotiate(string hub)
    {
        // A cookie from a two-factor sign-in on another device still says amr=mfa after 2FA is turned off.
        using var client = site.Visitor();
        var staff = await site.CreateUserAsync(twoFactor: false);

        var response = await NegotiateAsync(client, hub, staff, AppRoles.Admin, mfa: true);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task Visitor_Gets401AtHubNegotiate_NotARedirectToTheLoginPage()
    {
        using var client = site.Visitor();

        var response = await NegotiateAsync(client, "notifications", userId: null, role: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task EndedSession_Gets401AtHubNegotiate_NotARedirectToTheLoginPage()
    {
        using var client = site.Visitor();
        var student = await site.CreateUserAsync(twoFactor: false);
        // The test principal carries no session start time, so any cutoff ends it.
        site.Services.GetRequiredService<Madarik.Application.Common.Interfaces.IActiveUserSessionTracker>()
            .EndSessionsStartedBefore(student, TimeProvider.System.GetUtcNow(),
                Madarik.Application.Common.Interfaces.SessionEndReason.Locked);

        var response = await NegotiateAsync(client, "notifications", student, AppRoles.Student);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Theory]
    [InlineData(AppRoles.Instructor)]
    [InlineData(AppRoles.Admin)]
    public async Task RevokedStaffWithoutTwoFactor_Gets401AtHubNegotiate_Not403(string role)
    {
        using var client = site.Visitor();
        var staff = await site.CreateUserAsync(twoFactor: false);
        site.Services.GetRequiredService<Madarik.Application.Common.Interfaces.IActiveUserSessionTracker>()
            .EndSessionsStartedBefore(staff, TimeProvider.System.GetUtcNow(),
                Madarik.Application.Common.Interfaces.SessionEndReason.Locked);

        var response = await NegotiateAsync(client, "notifications", staff, role);

        // The session ended: the browser must reload and be signed out, not show "turn on two-factor".
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task OtherPages_StillRedirectAVisitorToTheLoginPage()
    {
        using var client = site.Visitor();

        var response = await client.GetAsync("/student/dashboard");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/account/login", response.Headers.Location?.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Healthz_SendsAnAdminWithoutTwoFactor_ToTheSecurityPage_LikeTheAdminArea()
    {
        // /healthz is admin-only but has a top-level route, outside the Admin area that the 2FA rule used to look at.
        using var client = site.Visitor();
        var withoutTwoFactor = await site.CreateUserAsync(twoFactor: false);
        var withTwoFactor = await site.CreateUserAsync(twoFactor: true);

        async Task<HttpResponseMessage> HealthzAsync(string userId)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/healthz");
            request.Headers.Add(UserHeader, userId);
            request.Headers.Add(RoleHeader, AppRoles.Admin);
            return await client.SendAsync(request);
        }

        var refused = await HealthzAsync(withoutTwoFactor);
        Assert.Equal(HttpStatusCode.Redirect, refused.StatusCode);
        Assert.Equal("/account/security?required=true", refused.Headers.Location?.ToString());

        Assert.Equal(HttpStatusCode.OK, (await HealthzAsync(withTwoFactor)).StatusCode);
    }

    [Fact]
    public async Task LayoutFlag_IsSetOnlyForStaffWhoMustTurnOnTwoFactor()
    {
        var staff = await site.CreateUserAsync(twoFactor: false);
        using var scope = site.Services.CreateScope();
        var gate = scope.ServiceProvider.GetRequiredService<Madarik.WebUI.Filters.StaffTwoFactorGate>();
        ClaimsPrincipal As(string role) => new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, staff), new Claim(ClaimTypes.Role, role)], "Test"));

        Assert.True(await gate.MustTurnItOnAsync(As(AppRoles.Instructor)));
        Assert.False(await gate.MustTurnItOnAsync(As(AppRoles.Student)));
    }
}
