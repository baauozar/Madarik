using System.Net;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Constants;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.IntegrationTests.Web;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// The middleware order, tested as the site runs it (Program.cs pipeline, environment "Testing"): authentication runs
/// before the session check, the rate limiter, authorization and the output cache. Each assertion would fail if one of
/// them moved in front of the step it depends on.
/// </summary>
public sealed class PipelineOrderTests(PipelineOrderTests.LimitedSite limited, PipelineOrderTests.CachingSite caching)
    : IClassFixture<PipelineOrderTests.LimitedSite>, IClassFixture<PipelineOrderTests.CachingSite>
{
    private const int GlobalPerMinute = 3;

    /// <summary>Every request counts against a global limit of three a minute per partition.</summary>
    public sealed class LimitedSite : SignedInSite
    {
        protected override void ConfigureSettings(IWebHostBuilder builder)
            => builder.UseSetting("RateLimiting:GlobalPerMinute", GlobalPerMinute.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>Records what the output cache stores; each request is a fresh visitor (no cookies kept).</summary>
    public sealed class CachingSite : SignedInSite
    {
        public PublicSiteRequestTests.RecordingStore Store { get; } = new();

        protected override bool HandleCookies => false;

        protected override void ConfigureServices(IServiceCollection services)
        {
            base.ConfigureServices(services);
            services.RemoveAll<IOutputCacheStore>();
            services.AddSingleton<IOutputCacheStore>(Store);
        }
    }

    private static async Task<HttpResponseMessage> NegotiateAsync(HttpClient client)
        => await client.PostAsync("/hubs/notifications/negotiate?negotiateVersion=1", null);

    [Fact]
    public async Task RateLimiter_CountsEachSignedInUserApart_BecauseAuthenticationRanBeforeIt()
    {
        using var first = limited.Browser(await limited.CreateUserAsync(), AppRoles.Student);
        using var second = limited.Browser(await limited.CreateUserAsync(), AppRoles.Student);

        for (var i = 0; i < GlobalPerMinute; i++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await first.GetAsync("/privacy")).StatusCode);
        var overTheLimit = await first.GetAsync("/privacy");
        // Same network, other account: a limiter that ran before authentication would see two anonymous visitors from
        // one address and refuse this one too.
        var otherAccount = await second.GetAsync("/privacy");

        Assert.Equal(HttpStatusCode.TooManyRequests, overTheLimit.StatusCode);
        Assert.Equal(HttpStatusCode.OK, otherAccount.StatusCode);
    }

    [Fact]
    public async Task EndedSession_Gets401AtHubNegotiate_BeforeTheRateLimiterAndTheHubPolicy()
    {
        // Staff without 2FA: the HubAccess policy alone would answer 403.
        var staff = await limited.CreateUserAsync(twoFactor: false);
        using var browser = limited.Browser(staff, AppRoles.Instructor);
        for (var i = 0; i < GlobalPerMinute; i++)
            await browser.GetAsync("/privacy");   // the limit is spent: a limiter in front of the session check answers 429
        limited.Services.GetRequiredService<IActiveUserSessionTracker>()
            .EndSessionsStartedBefore(staff, TimeProvider.System.GetUtcNow(), SessionEndReason.Locked);

        var response = await NegotiateAsync(browser);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task HubRefusal_KeepsItsBareStatusCode_WithoutTheErrorPage()
    {
        using var visitor = caching.Visitor();

        var response = await NegotiateAsync(visitor);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.DoesNotContain("<html", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SignedInPages_AreNeverStoredNorServedFromTheCache_WhileAVisitorsPageIs()
    {
        var member = await caching.CreateUserAsync();
        using var visitor = caching.Visitor();
        using var signedIn = caching.Browser(member, AppRoles.Student);
        var writes = caching.Store.Writes;

        var visitorPage = await visitor.GetAsync("/about-us");
        Assert.Equal(HttpStatusCode.OK, visitorPage.StatusCode);
        Assert.Equal(writes + 1, caching.Store.Writes);

        // The visitor's copy is now stored: a cache in front of authentication would hand it to the member.
        var memberPage = await signedIn.GetAsync("/about-us");
        var html = await memberPage.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, memberPage.StatusCode);
        Assert.Contains("action=\"/account/logout\"", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("action=\"/account/logout\"", await visitorPage.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(writes + 1, caching.Store.Writes);
    }
}
