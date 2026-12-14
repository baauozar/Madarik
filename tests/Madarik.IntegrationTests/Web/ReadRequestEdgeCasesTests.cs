using Madarik.WebUI.Middlewares;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// Edges of the two read-request guards: an empty GET labelled as a form carries nothing MVC could bind, and the error
/// page re-executed for a failed HEAD must answer it instead of turning the failure into a 405.
/// </summary>
public sealed class ReadRequestEdgeCasesTests
{
    private static HttpContext Get(string? contentType, long? contentLength)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Get;
        context.Request.ContentType = contentType;
        context.Request.ContentLength = contentLength;
        return context;
    }

    [Theory]
    [InlineData("application/x-www-form-urlencoded")]
    [InlineData("multipart/form-data; boundary=x")]
    public void EmptyGetLabelledAsAForm_IsNotABody(string contentType)
        => Assert.False(BodylessReadRequestMiddleware.CarriesABody(Get(contentType, 0)));

    [Theory]
    [InlineData("application/x-www-form-urlencoded", 7L)]
    [InlineData("application/x-www-form-urlencoded", null)]   // no length: the form may still stream in
    [InlineData("text/plain", 3L)]
    public void GetWithAFormOrAnyBody_StillCarriesABody(string contentType, long? length)
        => Assert.True(BodylessReadRequestMiddleware.CarriesABody(Get(contentType, length)));

    private static async Task<(int Status, bool Reached)> HeadAsync(Action<HttpContext> arrange)
    {
        var reached = false;
        var guard = new HeadOnlyOnReadOnlyPagesMiddleware(_ => { reached = true; return Task.CompletedTask; });
        var pipeline = new HeadAsGetMiddleware(guard.InvokeAsync);
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Head;
        context.Request.Path = "/error";
        arrange(context);

        await pipeline.InvokeAsync(context);
        return (context.Response.StatusCode, reached);
    }

    [Fact]
    public async Task HeadOnAPageThatDoesNotServeHead_Gets405()
    {
        var (status, reached) = await HeadAsync(_ => { });

        Assert.Equal(StatusCodes.Status405MethodNotAllowed, status);
        Assert.False(reached);
    }

    [Fact]
    public async Task ErrorPageReExecutedForAFailedHead_IsServed()
    {
        var (status, reached) = await HeadAsync(c => c.Features.Set<IExceptionHandlerFeature>(
            new ExceptionHandlerFeature { Error = new InvalidOperationException("boom"), Path = "/courses" }));

        Assert.True(reached);
        Assert.NotEqual(StatusCodes.Status405MethodNotAllowed, status);
    }
}
