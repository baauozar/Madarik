using Madarik.WebUI.Helpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Madarik.WebUI.Filters;

/// <summary>
/// A page opened with ?culture= (?culture=en, or the ?culture=ar override) keeps its language after a POST: the form's
/// action carries the culture (CultureFormTagHelper), and every own-site redirect the action answers with carries it on,
/// so the next page does not fall back to a cookie in the other language with a toast written in this one.
/// The language switch is skipped: it writes the chosen language into its redirect itself, and a ?culture=ar on the
/// switch request would otherwise be carried onto the bare Arabic address.
/// </summary>
public sealed class RedirectsKeepTheQueryCultureFilter : IResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Controller is Controllers.CultureController || QueryCulture.Of(context.HttpContext) is not { } culture)
            return;

        switch (context.Result)
        {
            case RedirectToActionResult toAction:
                toAction.RouteValues ??= new Microsoft.AspNetCore.Routing.RouteValueDictionary();
                toAction.RouteValues.TryAdd(QueryCulture.Key, culture);
                break;
            case RedirectToRouteResult toRoute:
                toRoute.RouteValues ??= new Microsoft.AspNetCore.Routing.RouteValueDictionary();
                toRoute.RouteValues.TryAdd(QueryCulture.Key, culture);
                break;
            case LocalRedirectResult local when WithCulture(local.Url, culture) is { } url:
                local.Url = url;
                break;
            case RedirectResult redirect when WithCulture(redirect.Url, culture) is { } url:
                redirect.Url = url;
                break;
        }
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }

    /// <summary>The own-site URL with culture added, or null for another site, the language switch, or one that has it.</summary>
    public static string? WithCulture(string url, string culture)
    {
        if (url.StartsWith("~/", StringComparison.Ordinal))   // LocalRedirect("~/x"): the app root, which here is the site root
            url = url[1..];
        if (!url.StartsWith('/') || url.StartsWith("//", StringComparison.Ordinal) || url.StartsWith("/\\", StringComparison.Ordinal) ||
            url.StartsWith("/culture/", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("?culture=", StringComparison.OrdinalIgnoreCase) || url.Contains("&culture=", StringComparison.OrdinalIgnoreCase))
            return null;

        var fragment = url.IndexOf('#');
        var (path, hash) = fragment < 0 ? (url, "") : (url[..fragment], url[fragment..]);
        return $"{path}{(path.Contains('?') ? '&' : '?')}{QueryCulture.Key}={Uri.EscapeDataString(culture)}{hash}";
    }
}
