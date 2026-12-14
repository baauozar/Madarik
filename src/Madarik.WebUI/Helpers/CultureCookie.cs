using Microsoft.AspNetCore.Localization;

namespace Madarik.WebUI.Helpers;

/// <summary>
/// The language cookie the site writes (language switch, and a form posted from a ?culture= page), in one place. It
/// picks the language of a bare URL (which is Arabic without it); ?culture= on the URL beats it. Never written on a GET page.
/// A live deployment names it with the __Host- prefix like the session, antiforgery and TempData cookies: the browser then
/// accepts it only when Secure, with Path=/ and no Domain, so a sibling subdomain cannot plant a language. Development and
/// the test host (plain http) keep ASP.NET's default name. One singleton, resolved at startup (AddServerHardening); the
/// language provider reads the same <see cref="Name"/> (SitePipelineExtensions.SiteLocalizationOptions).
/// </summary>
/// <param name="liveDeployment">DeploymentEnvironment.IsLiveDeployment of the host.</param>
public sealed class CultureCookie(bool liveDeployment)
{
    /// <summary>The language cookie of a live deployment.</summary>
    public const string HostOnlyName = "__Host-Madarik.Culture";

    public string Name { get; } = liveDeployment ? HostOnlyName : CookieRequestCultureProvider.DefaultCookieName;

    public bool IsPresent(HttpContext context) => context.Request.Cookies.ContainsKey(Name);

    public void Append(HttpContext context, string culture, DateTimeOffset nowUtc) =>
        context.Response.Cookies.Append(
            Name,
            CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture)),
            new CookieOptions
            {
                Path = "/",
                Expires = nowUtc.AddYears(1),
                HttpOnly = true,
                Secure = liveDeployment || context.Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                IsEssential = true
            });
}
