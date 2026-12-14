using System.Net;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebSockets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// CORS does not cover a WebSocket upgrade, so a foreign page could open a hub socket with the visitor's cookie. The
/// site's WebSocket middleware accepts upgrades only from the site's own origins. The test host's own WebSocket client
/// skips that middleware, so the options are checked by running the middleware directly, and the running site is
/// checked with a raw upgrade request.
/// </summary>
public sealed class HubWebSocketsOnlyFromTheSiteTests(HubWebSocketsOnlyFromTheSiteTests.UpgradableSite site)
    : IClassFixture<HubWebSocketsOnlyFromTheSiteTests.UpgradableSite>
{
    private static WebSocketOptions Options(string environment, string? publicBaseUrl = "https://madarik.example/",
        string? urls = null, string? allowedHosts = null)
        => SitePipelineExtensions.SiteWebSocketOptions(
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["App:PublicBaseUrl"] = publicBaseUrl,
                ["urls"] = urls,
                ["AllowedHosts"] = allowedHosts
            }).Build(),
            new HostEnv(environment));

    private static async Task<(int Status, bool ReachedTheHub)> UpgradeAsync(WebSocketOptions options, string origin)
    {
        var reached = false;
        var middleware = new WebSocketMiddleware(_ => { reached = true; return Task.CompletedTask; },
            Microsoft.Extensions.Options.Options.Create(options), NullLoggerFactory.Instance);
        var context = new DefaultHttpContext();
        context.Features.Set<IHttpUpgradeFeature>(new UpgradeFeature());
        context.Request.Method = "GET";
        context.Request.Path = "/hubs/notifications";
        context.Request.Headers.Connection = "Upgrade";
        context.Request.Headers.Upgrade = "websocket";
        context.Request.Headers.SecWebSocketVersion = "13";
        context.Request.Headers.SecWebSocketKey = Convert.ToBase64String(new byte[16]);
        context.Request.Headers.Origin = origin;

        await middleware.Invoke(context);
        return (context.Response.StatusCode, reached);
    }

    [Fact]
    public async Task AnUpgradeFromAForeignOrigin_IsRefused()
    {
        var (status, reached) = await UpgradeAsync(Options(Environments.Production), "https://evil.example");

        Assert.Equal(StatusCodes.Status403Forbidden, status);
        Assert.False(reached);
    }

    [Fact]
    public async Task AnUpgradeFromTheSitesOwnOrigin_ReachesTheHub()
        => Assert.True((await UpgradeAsync(Options(Environments.Production), "https://madarik.example")).ReachedTheHub);

    [Fact]
    public void Development_AlsoAcceptsTheAddressesTheSiteListensOn_ButProductionDoesNot()
    {
        Assert.Equal(["https://madarik.example", "http://localhost:5108"],
            Options(Environments.Development, urls: "https://madarik.example;http://localhost:5108").AllowedOrigins);
        Assert.Equal(["https://madarik.example"], Options(Environments.Production, urls: "http://localhost:5108").AllowedOrigins);
    }

    /// <summary>A visitor on the www alias kept the site but silently lost WebSockets; wildcard entries name no origin.</summary>
    [Fact]
    public async Task EveryConcreteAllowedHost_IsAnOrigin_WithThePublicSchemeAndPort()
    {
        var options = Options(Environments.Production, "https://madarik.example:8443/",
            allowedHosts: "madarik.example;www.madarik.example;*.madarik.example;*");

        Assert.Equal(["https://madarik.example:8443", "https://www.madarik.example:8443"], options.AllowedOrigins);
        Assert.True((await UpgradeAsync(options, "https://www.madarik.example:8443")).ReachedTheHub);
        Assert.Equal(StatusCodes.Status403Forbidden, (await UpgradeAsync(options, "https://evil.madarik.example:8443")).Status);
    }

    /// <summary>
    /// Entries that name no concrete host add no origin. A port in an entry ("madarik.example:8443") is dropped too:
    /// host filtering ignores the request's port and never matches a pattern that carries one, so no page loads there.
    /// </summary>
    [Theory]
    [InlineData("::1")]
    [InlineData(".madarik.example")]
    [InlineData(";;")]
    [InlineData("madarik.example:8443")]
    public async Task AllowedHostsShapesThatNameNoConcreteHost_AddNoOrigin(string allowedHosts)
    {
        var options = Options(Environments.Production, allowedHosts: allowedHosts);

        Assert.Equal(["https://madarik.example"], options.AllowedOrigins);
        Assert.Equal(StatusCodes.Status403Forbidden, (await UpgradeAsync(options, "https://evil.madarik.example")).Status);
    }

    /// <summary>Browsers send an international host in punycode in the Origin header.</summary>
    [Fact]
    public async Task AnInternationalDomain_MatchesThePunycodeOriginBrowsersSend()
    {
        var options = Options(Environments.Production, "https://مدارك.example/", allowedHosts: "www.مدارك.example");

        Assert.Equal(["https://xn--mgbph6eg.example", "https://www.xn--mgbph6eg.example"], options.AllowedOrigins);
        Assert.True((await UpgradeAsync(options, "https://xn--mgbph6eg.example")).ReachedTheHub);
    }

    /// <summary>No usable address would leave the list empty, which the middleware reads as "any origin".</summary>
    [Theory]
    [InlineData("Production", "", null)]
    [InlineData("Production", "not a url", null)]
    [InlineData("Development", null, "http://+:5000")]
    [InlineData("Development", null, "http://*:5000;https://+:5001")]
    public async Task WithoutAUsableAddress_EveryBrowserUpgradeIsRefused(string environment, string? publicBaseUrl, string? urls)
    {
        var options = Options(environment, publicBaseUrl, urls, allowedHosts: "madarik.example");

        Assert.NotEmpty(options.AllowedOrigins);
        Assert.Equal(StatusCodes.Status403Forbidden, (await UpgradeAsync(options, "https://evil.example")).Status);
        Assert.Equal(StatusCodes.Status403Forbidden, (await UpgradeAsync(options, "http://localhost:5000")).Status);
    }

    /// <summary>
    /// The running site (Program.cs pipeline) applies the check: removing UseSiteWebSockets fails this test. The site's
    /// own origin passes the check and meets the hub policy instead (401 for a visitor).
    /// </summary>
    [Theory]
    [InlineData("https://evil.example", HttpStatusCode.Forbidden)]
    [InlineData("https://madarik.example", HttpStatusCode.Unauthorized)]
    public async Task ForeignOriginWebSocketUpgrade_IsRefusedByTheRunningSite(string origin, HttpStatusCode expected)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/hubs/notifications");
        request.Headers.Connection.Add("Upgrade");
        request.Headers.Upgrade.ParseAdd("websocket");
        request.Headers.Add("Sec-WebSocket-Version", "13");
        request.Headers.Add("Sec-WebSocket-Key", Convert.ToBase64String(new byte[16]));
        request.Headers.Add("Origin", origin);

        var response = await site.Visitor().SendAsync(request);

        Assert.Equal(expected, response.StatusCode);
    }

    /// <summary>
    /// TestServer's HttpClient carries no upgrade feature (Kestrel does, and the test host's WebSocket client bypasses the
    /// middleware): a startup filter, outside the site's pipeline, gives upgrade requests the feature Kestrel would.
    /// </summary>
    public sealed class UpgradableSite : TestSite
    {
        protected override void ConfigureServices(IServiceCollection services)
            => services.AddTransient<IStartupFilter, UpgradableRequests>();

        private sealed class UpgradableRequests : IStartupFilter
        {
            public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
            {
                app.Use((context, rest) =>
                {
                    if (context.Request.Headers.Upgrade.Count > 0)
                        context.Features.Set<IHttpUpgradeFeature>(new UpgradeFeature());
                    return rest(context);
                });
                next(app);
            };
        }
    }

    private sealed class UpgradeFeature : IHttpUpgradeFeature
    {
        public bool IsUpgradableRequest => true;
        public Task<Stream> UpgradeAsync() => Task.FromResult<Stream>(new MemoryStream());
    }

    private sealed class HostEnv(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Madarik.WebUI";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
