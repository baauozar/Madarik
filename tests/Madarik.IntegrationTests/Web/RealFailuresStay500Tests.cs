using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Instructors.DTOs;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Middlewares;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// A real failure on a page was answered with a 302 to /error/500, and that page showed the id of the follow-up GET,
/// which no log line with the exception carries. Now the failing request itself answers 500, and the id on the page,
/// the X-Correlation-Id header and the logged exception are the same value.
/// </summary>
public sealed class RealFailuresStay500Tests(RealFailuresStay500Tests.Site site) : IClassFixture<RealFailuresStay500Tests.Site>
{
    public sealed class Site : TestSite
    {
        public ConcurrentQueue<string> Errors { get; } = new();

        protected override void ConfigureServices(IServiceCollection services)
        {
            services.RemoveAll<IInstructorReadRepository>();
            services.AddScoped<IInstructorReadRepository, BrokenInstructors>();
            // Serilog owns the logger factory, so the handler's own logger is replaced.
            services.AddSingleton<ILogger<GlobalExceptionHandler>>(new ErrorCapture(Errors));
        }
    }

    [Fact]
    public async Task AFailingPage_Answers500InPlace_WithTheLoggedCorrelationId()
    {
        using var client = site.Visitor();

        var response = await client.GetAsync("/instructors");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Null(response.Headers.Location);
        var correlationId = Assert.Single(response.Headers.GetValues(GlobalExceptionHandler.CorrelationHeader));
        Assert.Contains(correlationId, html, StringComparison.Ordinal);
        var logged = Assert.Single(site.Errors, e => e.Contains("instructors-are-down", StringComparison.Ordinal) && e.Contains(correlationId, StringComparison.Ordinal));
        Assert.Contains(correlationId, logged, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFailingPage_KeepsTheExceptionTypeOnTheRequestDurationMetric()
    {
        // SuppressDiagnosticsCallback = _ => true used to strip error.type from http.server.request.duration as well as
        // the duplicate log line, so a dashboard could not tell one exception type from another.
        var errorTypes = new ConcurrentBag<string>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == "Microsoft.AspNetCore.Hosting" && instrument.Name == "http.server.request.duration")
                l.EnableMeasurementEvents(instrument);
        };
        var seen = new ConcurrentBag<string>();
        listener.SetMeasurementEventCallback<double>((_, _, tags, _) =>
        {
            var all = new List<string>();
            foreach (var tag in tags) all.Add($"{tag.Key}={tag.Value}");
            seen.Add(string.Join(",", all));
            foreach (var tag in tags)
                if (tag.Key == "error.type" && tag.Value is string type)
                    errorTypes.Add(type);
        });
        listener.Start();

        using var client = site.Visitor();
        var response = await client.GetAsync("/instructors");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        for (var i = 0; i < 50 && errorTypes.IsEmpty; i++)
            await Task.Delay(20);   // the duration is recorded when the request ends, just after the response
        Assert.True(errorTypes.Contains(typeof(InvalidOperationException).FullName!), string.Join(" | ", seen));
    }

    [Fact]
    public async Task AnErrorCodeOutsideTheHttpErrorRange_IsNotAnErrorPage()
    {
        using var client = site.Visitor();
        var response = await client.GetAsync("/error/200");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private sealed class BrokenInstructors : IInstructorReadRepository
    {
        public Task<IReadOnlyList<InstructorCardDto>> GetAllInstructorsAsync(CancellationToken ct = default)
            => throw new InvalidOperationException("instructors-are-down");

        public Task<InstructorCardDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => throw new InvalidOperationException("instructors-are-down");
    }

    private sealed class ErrorCapture(ConcurrentQueue<string> errors) : ILogger<GlobalExceptionHandler>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error)
                errors.Enqueue($"{formatter(state, exception)} | {exception?.Message}");
        }
    }
}
