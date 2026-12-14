using Madarik.WebUI.Helpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Madarik.WebUI.Filters;

/// <summary>
/// A form posted from a ?culture= page (?culture=en, or the ?culture=ar override; its action carries the language,
/// CultureFormTagHelper) keeps that language after
/// the post: when the visitor has no language cookie yet, the POST response writes one, so the redirect that follows
/// (sign-in, sign-up confirmation, contact thank-you) and the next pages stay in the language the form was filled in.
/// A global action filter, so it runs only after authorization and antiforgery validation passed: a cross-site POST
/// without a valid token never sets the visitor's language. Not on actions that opt out of antiforgery, and only on
/// POST: a GET may be stored by the output cache, and a public page never writes a cookie for a visitor. An existing
/// cookie is left alone; it is the visitor's own choice from the language switch.
/// </summary>
public sealed class QueryCultureCookieFilter(TimeProvider clock, CultureCookie cultureCookie) : IActionFilter
{
    public void OnActionExecuting(ActionExecutingContext context)
    {
        var http = context.HttpContext;
        if (!HttpMethods.IsPost(http.Request.Method) ||
            context.FindEffectivePolicy<IAntiforgeryPolicy>() is null or IgnoreAntiforgeryTokenAttribute ||
            QueryCulture.Of(http) is not { } culture ||
            cultureCookie.IsPresent(http))
            return;

        cultureCookie.Append(http, culture, clock.GetUtcNow());
    }

    public void OnActionExecuted(ActionExecutedContext context)
    {
    }
}
