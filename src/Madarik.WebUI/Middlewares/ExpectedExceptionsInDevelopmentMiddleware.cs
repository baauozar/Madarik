namespace Madarik.WebUI.Middlewares;

/// <summary>
/// Development only, right inside UseDeveloperExceptionPage: a not-found, validation or business-rule exception gets
/// the same answer as in Production (404, 400, notice) through <see cref="GlobalExceptionHandler"/>. Without it, the
/// developer page turned every NotFoundException (for example another instructor's course id) into a 500. Any other
/// exception is rethrown, so real failures still show the developer page.
/// </summary>
public sealed class ExpectedExceptionsInDevelopmentMiddleware(RequestDelegate next, GlobalExceptionHandler handler)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception exception) when (!context.Response.HasStarted)
        {
            context.Response.Clear();
            if (!await handler.TryHandleExpectedAsync(context, exception, context.RequestAborted))
                throw;
        }
    }
}
