using Microsoft.AspNetCore.Http.Features;
using Microsoft.Net.Http.Headers;

namespace Madarik.WebUI.Middlewares;

/// <summary>
/// A GET/HEAD with a body returns 400. MVC binds form fields on GET too, but the cache key, the search policy and the rate limit see
/// only the query: a GET /courses with a q=... body used to store a filtered page under /courses for all visitors (and slug=/id= for detail pages).
/// No browser sends a body with GET. It runs right after UseForwardedHeaders, before anything reads the request.
/// </summary>
public sealed class BodylessReadRequestMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        if (CarriesABody(context))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return Task.CompletedTask;
        }

        return next(context);
    }

    public static bool CarriesABody(HttpContext context)
    {
        var request = context.Request;
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
            return false;

        return request.ContentLength > 0 ||
               request.Headers.ContainsKey(HeaderNames.TransferEncoding) ||
               // Some clients label an empty GET as a form; Content-Length: 0 says there is nothing to bind.
               (request.HasFormContentType && request.ContentLength is not 0) ||
               // HTTP/2 and HTTP/3: a body with no Content-Length or Transfer-Encoding (the request did not end with the headers).
               (request.ContentLength is null && context.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true);
    }
}
