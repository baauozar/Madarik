using Microsoft.AspNetCore.Localization;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>
/// A bare URL is the Arabic page. A test about something other than the language that reads the English text sends the
/// language cookie the switch writes, so it keeps requesting the same addresses (no ?culture=en in its URLs, forms or redirects).
/// </summary>
public static class EnglishPages
{
    /// <summary>
    /// The language cookie name on the test host (CultureCookie.Name; a live deployment uses __Host-Madarik.Culture).
    /// FormsKeepTheUrlLanguageTests.TheTestsLanguageCookie_IsTheOneTheTestHostReads keeps the two in step.
    /// </summary>
    public static readonly string CookieName = CookieRequestCultureProvider.DefaultCookieName;

    public static readonly string Cookie =
        $"{CookieName}={Uri.EscapeDataString(CookieRequestCultureProvider.MakeCookieValue(new RequestCulture("en")))}";

    public static HttpClient InEnglish(this HttpClient client)
    {
        client.DefaultRequestHeaders.Add("Cookie", Cookie);
        return client;
    }
}
