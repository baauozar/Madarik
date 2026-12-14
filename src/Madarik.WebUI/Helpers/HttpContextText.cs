using Microsoft.Extensions.Localization;

namespace Madarik.WebUI.Helpers;

/// <summary>Translated text from SharedResource for filters and middleware that do not inherit MadarikControllerBase (so they have no Text).</summary>
public static class HttpContextText
{
    public static string Text(this HttpContext http, string key)
        => http.RequestServices.GetRequiredService<IStringLocalizer<SharedResource>>()[key].Value;
}
