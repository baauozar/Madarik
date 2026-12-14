using System.Net;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// ForwardLimit was fixed at 2: behind three trusted proxies the client IP became the edge's address, so everyone behind one
/// edge shared the sign-in limit (5 a minute). It is App:ForwardLimit now. The "refuse to start" guards use one predicate,
/// so Staging is hardened like Production.
/// </summary>
public sealed class ForwardedHopsTests
{
    private static IConfiguration Config(string? limit) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { [ForwardedHops.ConfigKey] = limit }).Build();

    [Theory]
    [InlineData(null, 2)]
    [InlineData("3", 3)]
    [InlineData("0", null)]
    public void TheLimit_ComesFromConfiguration(string? configured, int? expected)
        => Assert.Equal(expected, ForwardedHops.Limit(Config(configured)));

    [Theory]
    [InlineData("3", "203.0.113.7")]
    [InlineData(null, "198.51.100.1")]   // the old fixed limit: stops at the edge
    public async Task ThreeTrustedProxies_GiveTheClientsAddress_WhenTheLimitSaysThree(string? configured, string expectedClient)
    {
        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor,
            ForwardLimit = ForwardedHops.Limit(Config(configured)),
        };
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("198.51.100.0/24"));   // edge
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("10.0.0.0/8"));        // load balancer and nginx

        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.3");   // nginx
        context.Request.Headers["X-Forwarded-For"] = "203.0.113.7, 198.51.100.1, 10.0.0.2";

        await new ForwardedHeadersMiddleware(_ => Task.CompletedTask, NullLoggerFactory.Instance, Options.Create(options)).Invoke(context);

        Assert.Equal(expectedClient, context.Connection.RemoteIpAddress!.ToString());
    }

    [Theory]
    [InlineData("Production", false, true)]
    [InlineData("Staging", false, true)]
    [InlineData("Production", true, true)]   // the flag exempts only the environment named Testing
    [InlineData("Development", false, false)]
    [InlineData("Testing", true, false)]     // the integration-test host
    [InlineData("Testing", false, true)]     // a QA server named "Testing" is a live deployment
    public void LiveDeployments_AreEverythingButDevelopmentAndTheTestHost(string environment, bool testHostFlag, bool live)
    {
        var settings = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddInMemoryCollection(testHostFlag ? new Dictionary<string, string?> { [DeploymentEnvironment.TestHostKey] = "true" } : [])
            .Build();
        Assert.Equal(live, new Microsoft.Extensions.Hosting.Internal.HostingEnvironment { EnvironmentName = environment }.IsLiveDeployment(settings));
    }

    /// <summary>
    /// The whole site behind three trusted proxies (edge 198.51.100.0/24, load balancer and nginx in 10.0.0.0/8); every
    /// request arrives from nginx at 10.0.0.3.
    /// </summary>
    private sealed class ProxiedSite(string? forwardLimit) : TestSite
    {
        protected override void ConfigureSettings(IWebHostBuilder builder)
        {
            builder.UseSetting("App:TrustedProxies:0", "198.51.100.0/24");
            builder.UseSetting("App:TrustedProxies:1", "10.0.0.0/8");
            if (forwardLimit is not null)
                builder.UseSetting(ForwardedHops.ConfigKey, forwardLimit);
        }

        protected override void ConfigureServices(IServiceCollection services)
            => services.AddSingleton<IStartupFilter, FromNginx>();

        private sealed class FromNginx : IStartupFilter
        {
            public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
            {
                app.Use((context, nextMiddleware) =>
                {
                    context.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.3");
                    return nextMiddleware(context);
                });
                next(app);
            };
        }
    }

    [Theory]
    [InlineData("3", "203.0.113.7")]
    [InlineData(null, "198.51.100.1")]   // the default limit (2) stops at the edge
    public async Task TheSite_RecordsTheClientAddress_ThatTheConfiguredLimitReaches(string? configured, string expectedClient)
    {
        await using var site = new ProxiedSite(configured);
        using var browser = site.Visitor();
        var form = await browser.GetStringAsync("/account/login");

        // A sign-in with an unregistered email writes an audit row with the client address the pipeline resolved.
        using var post = new HttpRequestMessage(HttpMethod.Post, "/account/login")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(form),
                ["Email"] = $"{Guid.NewGuid():N}@nobody.test",
                ["Password"] = "Not-A-Real-Password-1",
            })
        };
        post.Headers.Add("X-Forwarded-For", "203.0.113.7, 198.51.100.1, 10.0.0.2");
        var response = await browser.SendAsync(post);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);   // the refused sign-in form comes back
        using var scope = site.Services.CreateScope();
        var row = await scope.ServiceProvider.GetRequiredService<AppDbContext>().AdminAuditLogs
            .SingleAsync(l => l.ActionName == "Login.UnknownEmail");
        Assert.Equal(expectedClient, row.IpAddress);
    }
}
