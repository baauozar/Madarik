using System.Net;
using System.Reflection;
using System.Text;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Extensions;
using Madarik.WebUI.Middlewares;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>Search limit per IP (browsing without search text is not limited), and HEAD answers like GET with no body.</summary>
public sealed class RequestHardeningTests
{
    private static async Task<IHost> StartAsync(Action<IApplicationBuilder> configure, int searchPerMinute = 3)
    {
        var host = new HostBuilder()
            .ConfigureWebHost(web => web
                .UseTestServer()
                .ConfigureServices(services =>
                {
                    var configuration = new ConfigurationBuilder()
                        .AddInMemoryCollection(new Dictionary<string, string?> { ["RateLimiting:SearchPerMinute"] = searchPerMinute.ToString(System.Globalization.CultureInfo.InvariantCulture) })
                        .Build();
                    services.AddRouting();
                    services.AddRateLimiter(o => o.RejectionStatusCode = StatusCodes.Status429TooManyRequests);
                    services.AddSearchRateLimiting(configuration);
                })
                .Configure(configure))
            .Build();
        await host.StartAsync();
        return host;
    }

    private static Task<HttpContext> GetAsync(IHost host, string path, string query, string ip, string method = "GET")
        => host.GetTestServer().SendAsync(c =>
        {
            c.Request.Method = method;
            c.Request.Path = path;
            c.Request.QueryString = new QueryString(query);
            c.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        });

    [Fact]
    public async Task SearchRequests_AreLimitedPerIp_BrowsingIsNot()
    {
        using var host = await StartAsync(app =>
        {
            app.UseRouting();
            app.UseRateLimiter();
            app.UseEndpoints(e =>
            {
                e.MapGet("/courses", () => "catalogue").RequireRateLimiting(RateLimitingExtensions.SearchPolicy);
                e.MapGet("/courses/live-search", () => "json").RequireRateLimiting(RateLimitingExtensions.SearchPolicy)
                    .WithMetadata(new CountsEveryRequestAsSearchAttribute());
            });
        });

        for (var i = 0; i < 3; i++)
            Assert.Equal(200, (await GetAsync(host, "/courses", "?q=sql", "10.0.0.1")).Response.StatusCode);
        Assert.Equal(429, (await GetAsync(host, "/courses", "?q=sql", "10.0.0.1")).Response.StatusCode);
        Assert.Equal(429, (await GetAsync(host, "/courses", "?s=other", "10.0.0.1")).Response.StatusCode);   // the blog parameter shares the bucket

        // Browsing (no q or s key) is never limited, and another visitor has their own bucket.
        for (var i = 0; i < 10; i++)
            Assert.Equal(200, (await GetAsync(host, "/courses", "?page=2&category=data", "10.0.0.1")).Response.StatusCode);
        Assert.Equal(200, (await GetAsync(host, "/courses", "?q=sql", "10.0.0.2")).Response.StatusCode);

        // An empty or blank q is a search too: it skips the cache like any other search text.
        Assert.Equal(200, (await GetAsync(host, "/courses", "?q=", "10.0.0.4")).Response.StatusCode);
        Assert.Equal(200, (await GetAsync(host, "/courses", "?q=%20", "10.0.0.4")).Response.StatusCode);
        Assert.Equal(200, (await GetAsync(host, "/courses", "?s=", "10.0.0.4")).Response.StatusCode);
        Assert.Equal(429, (await GetAsync(host, "/courses", "?q=", "10.0.0.4")).Response.StatusCode);

        // Live search reaches the database on every call, even without text.
        for (var i = 0; i < 3; i++)
            Assert.Equal(200, (await GetAsync(host, "/courses/live-search", "?category=data", "10.0.0.3")).Response.StatusCode);
        Assert.Equal(429, (await GetAsync(host, "/courses/live-search", "?category=data", "10.0.0.3")).Response.StatusCode);
    }

    [Theory]
    [InlineData(typeof(CoursesController), nameof(CoursesController.Index))]
    [InlineData(typeof(CoursesController), nameof(CoursesController.LiveSearch))]
    [InlineData(typeof(BlogController), nameof(BlogController.Index))]
    public void SearchActions_UseTheSearchPolicy(Type controller, string action)
    {
        var method = controller.GetMethod(action)!;
        Assert.Equal(RateLimitingExtensions.SearchPolicy, method.GetCustomAttribute<EnableRateLimitingAttribute>()?.PolicyName);
    }

    [Fact]
    public void CertificatePdf_UsesItsPerIpPolicy()
        => Assert.Equal(RateLimitingExtensions.CertificatePdfPolicy,
            typeof(VerifyCertificateController).GetMethod(nameof(VerifyCertificateController.DownloadPdf))!
                .GetCustomAttribute<EnableRateLimitingAttribute>()?.PolicyName);

    [Fact]
    public void LiveSearch_CountsEveryRequest()
        => Assert.NotNull(typeof(CoursesController).GetMethod(nameof(CoursesController.LiveSearch))!.GetCustomAttribute<CountsEveryRequestAsSearchAttribute>());

    [Fact]
    public async Task HeadRequest_ToAPublicPage_Returns200WithoutBody()
    {
        string? methodSeenByTheApp = null;
        using var host = await StartAsync(app =>
        {
            app.UseMiddleware<HeadAsGetMiddleware>();
            app.UseRouting();
            app.UseEndpoints(e => e.MapGet("/courses", async context =>
            {
                methodSeenByTheApp = context.Request.Method;
                context.Response.ContentType = "text/html; charset=utf-8";
                await context.Response.WriteAsync("<h1>Courses</h1>");
            }));
        });

        var head = await GetAsync(host, "/courses", "", "10.0.0.1", HttpMethods.Head);
        Assert.Equal(200, head.Response.StatusCode);
        Assert.Equal("text/html; charset=utf-8", head.Response.ContentType);
        Assert.Equal("", await ReadBodyAsync(head));
        Assert.Equal(HttpMethods.Get, methodSeenByTheApp);   // [HttpGet] routes match, and the output cache shares the GET entry
        Assert.Equal(HttpMethods.Head, head.Request.Method);

        var get = await GetAsync(host, "/courses", "", "10.0.0.1");
        Assert.Equal("<h1>Courses</h1>", await ReadBodyAsync(get));
    }

    private static async Task<string> ReadBodyAsync(HttpContext context)
    {
        using var reader = new StreamReader(context.Response.Body, Encoding.UTF8);
        return await reader.ReadToEndAsync();
    }

    [Fact]
    public async Task WithoutTheMiddleware_HeadDoesNotMatchAGetEndpoint()
    {
        using var host = await StartAsync(app =>
        {
            app.UseRouting();
            app.UseEndpoints(e => e.MapGet("/courses", () => "catalogue"));
        });

        Assert.NotEqual(200, (await GetAsync(host, "/courses", "", "10.0.0.1", HttpMethods.Head)).Response.StatusCode);
    }
}
