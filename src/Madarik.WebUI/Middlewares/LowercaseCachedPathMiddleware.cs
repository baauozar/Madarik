using Microsoft.AspNetCore.OutputCaching;

namespace Madarik.WebUI.Middlewares;

/// <summary>
/// The cache key did not distinguish letter case in the path, so /COURSES and /courses shared one copy: the first visitor decided what was stored
/// (an uppercase canonical used to reach all /courses visitors). The key is now case sensitive (UseCaseSensitivePaths), and here:
/// a GET/HEAD to an endpoint that has OutputCache and whose path changes when lowercased is redirected with 301 to lowercase before the cache, so memory
/// does not fill with a copy for every letter-case combination. It runs after UseRouting (it needs the endpoint) and before UseOutputCache.
/// /verify/{code} and token links have no OutputCache so they are left alone (the code in them is sometimes case sensitive).
/// </summary>
public sealed class LowercaseCachedPathMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        var path = request.Path.Value;

        if ((HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)) &&
            !string.IsNullOrEmpty(path) &&
            IsOutputCached(context.GetEndpoint()))
        {
            // The lowered path itself, not char.IsUpper: some upper-case letters have no lower-case form (ℂ), so
            // redirecting on IsUpper sent the browser to the same URL forever.
            var lowered = path.ToLowerInvariant();
            if (string.Equals(lowered, path, System.StringComparison.Ordinal))
                return next(context);

            var lower = new PathString(lowered).ToUriComponent();
            // "//host" would be read as another site.
            if (!lower.StartsWith("//", System.StringComparison.Ordinal))
            {
                context.Response.StatusCode = StatusCodes.Status301MovedPermanently;
                context.Response.Headers.Location = request.PathBase.ToUriComponent() + lower + request.QueryString.ToUriComponent();
                return Task.CompletedTask;
            }
        }

        return next(context);
    }

    private static bool IsOutputCached(Endpoint? endpoint)
        => endpoint?.Metadata.GetMetadata<OutputCacheAttribute>() is not null ||
           endpoint?.Metadata.GetMetadata<IOutputCachePolicy>() is not null;
}
