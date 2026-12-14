using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Madarik.WebUI.Services;

/// <summary>
/// CookieTempDataProvider sends "Set-Cookie: delete" on every page that reads TempData (and _Toast in the layout always reads it)
/// even if the visitor does not have the cookie at all, and OutputCache stores no response that has Set-Cookie, so no public page was stored.
/// This wrapper sends the delete only if the cookie really arrived in the request; writing and reading stay as they are.
/// </summary>
public sealed class QuietCookieTempDataProvider(CookieTempDataProvider inner, IOptions<CookieTempDataProviderOptions> options)
    : ITempDataProvider
{
    private readonly string _cookieName = options.Value.Cookie.Name ?? CookieTempDataProvider.CookieName;

    public IDictionary<string, object> LoadTempData(HttpContext context) => inner.LoadTempData(context);

    public void SaveTempData(HttpContext context, IDictionary<string, object> values)
    {
        // A large cookie is split (name, nameC1, nameC2...) so we match on the prefix
        if (values.Count == 0 &&
            !context.Request.Cookies.Keys.Any(k => k.StartsWith(_cookieName, StringComparison.Ordinal)))
            return;

        inner.SaveTempData(context, values);
    }
}

public static class QuietTempDataServiceCollectionExtensions
{
    /// <summary>After AddControllersWithViews: replaces the TempData provider with the wrapper above.</summary>
    public static IServiceCollection AddQuietTempDataCookies(this IServiceCollection services)
    {
        services.TryAddSingleton<CookieTempDataProvider>();
        services.Replace(ServiceDescriptor.Singleton<ITempDataProvider, QuietCookieTempDataProvider>());
        return services;
    }
}
