using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.OutputCaching;

namespace Madarik.WebUI.Services;

/// <summary>
/// Disables the cache completely for a signed-in user: it does not read the visitors' copy (the review form and sign-out button used to disappear)
/// and does not store their own page where others would see it. The same for a visitor who carries a TempData cookie (a notice after a redirect):
/// the cached copy would not show their notice or clear the cookie, so they go through to the live page.
/// </summary>
public sealed class AnonymousOnlyOutputCachePolicy : IOutputCachePolicy
{
    public ValueTask CacheRequestAsync(OutputCacheContext context, CancellationToken cancellation)
    {
        var isAuthenticated = context.HttpContext.User.Identity?.IsAuthenticated == true;
        var bypass = isAuthenticated || context.HttpContext.Request.Cookies.Keys.Any(k =>
            k.StartsWith("Madarik.Identity", StringComparison.Ordinal) ||
            k.StartsWith(".AspNetCore.Identity", StringComparison.Ordinal) ||
            k.StartsWith(CookieTempDataProvider.CookieName, StringComparison.Ordinal));

        if (bypass)
        {
            context.EnableOutputCaching = false;
            context.AllowCacheLookup = false;
            context.AllowCacheStorage = false;
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask ServeFromCacheAsync(OutputCacheContext context, CancellationToken cancellation)
        => ValueTask.CompletedTask;

    public ValueTask ServeResponseAsync(OutputCacheContext context, CancellationToken cancellation)
        => ValueTask.CompletedTask;
}
