using Madarik.WebUI.Services;
using Microsoft.AspNetCore.Diagnostics;

namespace Madarik.WebUI.Middlewares;

/// <summary>
/// Hub requests keep their bare status code (401 ended session, 403 staff without 2FA). Re-executed as a POST to
/// /error/{code}, antiforgery turned them into a 302 to the login page and the browser client kept reconnecting.
/// Runs right after UseStatusCodePagesWithReExecute, which adds the feature this turns off.
/// </summary>
public sealed class HubStatusCodesMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        if (IsHubRequest(context.Request.Path) && context.Features.Get<IStatusCodePagesFeature>() is { } statusPages)
            statusPages.Enabled = false;
        return next(context);
    }

    public static bool IsHubRequest(PathString path)
        => path.StartsWithSegments(ActiveSessionTrackingMiddleware.HubsPath, StringComparison.OrdinalIgnoreCase);
}
