namespace Madarik.WebUI.Middlewares;

/// <summary>
/// HEAD is served as GET without a body. MVC actions with [HttpGet] do not match HEAD, so every HEAD (link checkers, monitoring tools,
/// some crawlers) reached MapFallback and returned 404. It runs after static files (which answer HEAD themselves) and before routing and the cache, so the
/// site sees the request as GET and shares the same cache copy, and the body is dropped here (Kestrel drops it for HEAD too, but relying on it alone does not
/// cover TestServer or another host). Which endpoints are served this way is decided by <see cref="HeadOnlyOnReadOnlyPagesMiddleware"/> after routing.
/// </summary>
public sealed class HeadAsGetMiddleware(RequestDelegate next)
{
    private const string HeadItem = "Madarik.HeadServedAsGet";

    /// <summary>The original request was HEAD (the method is now GET so routing matches).</summary>
    public static bool IsHeadServedAsGet(HttpContext context) => context.Items.ContainsKey(HeadItem);

    public async Task InvokeAsync(HttpContext context)
    {
        if (!HttpMethods.IsHead(context.Request.Method))
        {
            await next(context);
            return;
        }

        var originalBody = context.Response.Body;
        context.Request.Method = HttpMethods.Get;
        context.Items[HeadItem] = true;
        context.Response.Body = Stream.Null;
        try
        {
            await next(context);
        }
        finally
        {
            context.Response.Body = originalBody;
            context.Request.Method = HttpMethods.Head;
            context.Items.Remove(HeadItem);
        }
    }
}
