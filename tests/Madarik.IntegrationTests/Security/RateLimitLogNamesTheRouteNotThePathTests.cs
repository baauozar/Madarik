using System.Collections.Concurrent;
using System.Net;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// The rate-limit rejection log wrote the request path, so /verify/{code} put certificate codes (which name a person)
/// into the logs. It now writes the route template.
/// </summary>
public sealed class RateLimitLogNamesTheRouteNotThePathTests(RateLimitLogNamesTheRouteNotThePathTests.Site site)
    : IClassFixture<RateLimitLogNamesTheRouteNotThePathTests.Site>
{
    public sealed class Site : TestSite
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        protected override void ConfigureServices(IServiceCollection services)
        {
            services.RemoveAll<ILoggerFactory>();
            services.AddSingleton<ILoggerFactory>(new LoggerFactory([new Capture(Lines)]));
        }
    }

    [Fact]
    public async Task ARejectedCertificateLookup_IsLoggedWithTheRouteTemplate_NotTheCode()
    {
        using var client = site.Visitor();
        HttpStatusCode status = default;
        for (var i = 0; i < 15 && status != HttpStatusCode.TooManyRequests; i++)
            status = (await client.GetAsync($"/verify/MDK-SECRET-{i:D4}")).StatusCode;
        Assert.Equal(HttpStatusCode.TooManyRequests, status);

        var rejected = Assert.Single(site.Lines, l => l.StartsWith("Rate limit rejected", StringComparison.Ordinal));
        Assert.Contains("verify/{certificateCode?}", rejected, StringComparison.Ordinal);
        Assert.DoesNotContain("MDK-SECRET", rejected, StringComparison.Ordinal);
    }

    private sealed class Capture(ConcurrentQueue<string> lines) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => lines.Enqueue(formatter(state, exception));
        public void Dispose() { }
    }
}
