using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.WebUtilities;

namespace Madarik.WebUI.Helpers;

/// <summary>
/// The error page of a ?culture=en address in English (and of a ?culture=ar one in Arabic). UseStatusCodePagesWithReExecute
/// runs "/error/404" without the original query string, so the page fell back to the cookie or the Arabic default (Arabic
/// on the English canonical URL). This reads ?culture= from the original request. A QueryStringRequestCultureProvider, so
/// <see cref="QueryCulture.Of"/> still sees a URL-chosen language and the page's links keep it.
/// </summary>
public sealed class ReExecutedQueryCultureProvider : QueryStringRequestCultureProvider
{
    public ReExecutedQueryCultureProvider()
    {
        QueryStringKey = QueryCulture.Key;
        UIQueryStringKey = QueryCulture.Key;
    }

    public override Task<ProviderCultureResult?> DetermineProviderCultureResult(HttpContext httpContext)
    {
        var original = httpContext.Features.Get<IStatusCodeReExecuteFeature>()?.OriginalQueryString;
        if (string.IsNullOrEmpty(original) ||
            !QueryHelpers.ParseQuery(original).TryGetValue(QueryCulture.Key, out var culture) ||
            string.IsNullOrWhiteSpace(culture))
            return NullProviderCultureResult;

        return Task.FromResult<ProviderCultureResult?>(new ProviderCultureResult(culture.ToString()));
    }
}
