using Madarik.Application.Common.Exceptions;
using Madarik.WebUI.Middlewares;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// The X-Correlation-Id header ties a report to its log line. It was set only on the expected errors (400, 404, 409), so
/// a 500, the one a user most needs to report, came back without it.
/// </summary>
public sealed class EveryHandledErrorCarriesTheCorrelationIdTests
{
    private static GlobalExceptionHandler Handler() => new(NullLogger<GlobalExceptionHandler>.Instance, new NoTempData());

    private static DefaultHttpContext Request(bool json)
    {
        var http = new DefaultHttpContext { TraceIdentifier = "trace-42" };
        http.Response.Body = new MemoryStream();
        if (json)
            http.Request.Headers.Accept = "application/json";
        return http;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUnexpectedFailure_Answers500_WithTheCorrelationIdHeader(bool json)
    {
        var http = Request(json);

        // JSON is answered here; a page request is left to UseExceptionHandler("/error"), which re-executes in place
        // (no redirect), so the request keeps its 500 and its TraceIdentifier.
        Assert.Equal(json, await Handler().TryHandleAsync(http, new InvalidOperationException("boom"), CancellationToken.None));
        Assert.Equal(StatusCodes.Status500InternalServerError, http.Response.StatusCode);
        Assert.Equal(string.Empty, http.Response.Headers.Location.ToString());
        Assert.Equal("trace-42", http.Response.Headers[GlobalExceptionHandler.CorrelationHeader]);
    }

    [Fact]
    public async Task AConcurrencyConflictOutsideAjax_IsARealFailure_WithTheHeader()
    {
        var http = Request(json: false);

        Assert.False(await Handler().TryHandleExpectedAsync(http, new DbUpdateConcurrencyException(), CancellationToken.None));
        Assert.False(http.Response.Headers.ContainsKey(GlobalExceptionHandler.CorrelationHeader));   // the expected path leaves it alone

        Assert.False(await Handler().TryHandleAsync(http, new DbUpdateConcurrencyException(), CancellationToken.None));
        Assert.Equal(StatusCodes.Status500InternalServerError, http.Response.StatusCode);
        Assert.Equal("trace-42", http.Response.Headers[GlobalExceptionHandler.CorrelationHeader]);
    }

    [Fact]
    public async Task ExpectedErrors_KeepTheHeaderToo()
    {
        var notFound = Request(json: true);
        Assert.True(await Handler().TryHandleAsync(notFound, new NotFoundException("Course", "x"), CancellationToken.None));
        Assert.Equal(StatusCodes.Status404NotFound, notFound.Response.StatusCode);
        Assert.Equal("trace-42", notFound.Response.Headers[GlobalExceptionHandler.CorrelationHeader]);

        var conflict = Request(json: true);
        conflict.RequestServices = new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider();
        Assert.True(await Handler().TryHandleAsync(conflict, new DbUpdateConcurrencyException(), CancellationToken.None));
        Assert.Equal(StatusCodes.Status409Conflict, conflict.Response.StatusCode);
        Assert.Equal("trace-42", conflict.Response.Headers[GlobalExceptionHandler.CorrelationHeader]);
    }

    private sealed class NoTempData : ITempDataDictionaryFactory
    {
        public ITempDataDictionary GetTempData(HttpContext context) => throw new NotSupportedException();
    }
}
