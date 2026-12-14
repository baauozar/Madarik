using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Net.Http.Headers;

namespace Madarik.WebUI.Middlewares;

/// <summary>
/// A GET page answers HEAD too (<see cref="HeadAsGetMiddleware"/>). For endpoints that carry no OutputCache: pages that change nothing
/// and that a link checker or monitoring needs (the home page, /health/*).
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class ServesHeadAttribute : Attribute;

/// <summary>
/// HEAD is served as GET only on an allow list: cached public pages (OutputCache, read-only by nature) and anything that carries
/// <see cref="ServesHeadAttribute"/>. Others return 405 with Allow: GET without running the action: some GET pages change state
/// (/account/deleted consumes TempData), and a new GET page stays protected automatically.
/// It runs after UseRouting (it needs the endpoint) and before authentication and the cache.
/// </summary>
public sealed class HeadOnlyOnReadOnlyPagesMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        if (HeadAsGetMiddleware.IsHeadServedAsGet(context) &&
            context.Features.Get<IStatusCodeReExecuteFeature>() is null &&
            // The error page re-executed by UseExceptionHandler must answer the HEAD that failed, not turn it into a 405.
            context.Features.Get<IExceptionHandlerFeature>() is null &&
            !ServesHead(context.GetEndpoint()))
        {
            context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            context.Response.Headers[HeaderNames.Allow] = HttpMethods.Get;
            return Task.CompletedTask;
        }

        return next(context);
    }

    public static bool ServesHead(Endpoint? endpoint)
        => endpoint is not null &&
           (endpoint.Metadata.GetMetadata<ServesHeadAttribute>() is not null ||
            endpoint.Metadata.GetMetadata<OutputCacheAttribute>() is not null ||
            endpoint.Metadata.GetMetadata<IOutputCachePolicy>() is not null);
}
