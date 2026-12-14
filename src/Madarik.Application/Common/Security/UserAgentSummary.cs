namespace Madarik.Application.Common.Security;

/// <summary>
/// "Chrome · Windows" from a full user-agent string. The admin pages showed the raw header ("Mozilla/5.0 (Windows NT
/// 10.0; Win64; x64) AppleWebKit…"), cut in the middle; a person reads the browser and the system. Names of products
/// stay as they are in both languages.
/// </summary>
public static class UserAgentSummary
{
    public static string Describe(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
            return "—";

        var browser = Browser(userAgent);
        var system = System(userAgent);
        return (browser, system) switch
        {
            (null, null) => "—",
            (null, _) => system!,
            (_, null) => browser,
            _ => $"{browser} · {system}"
        };
    }

    private static string? Browser(string ua) =>
        Has(ua, "Edg/") ? "Edge"
        : Has(ua, "OPR/") || Has(ua, "Opera") ? "Opera"
        : Has(ua, "SamsungBrowser") ? "Samsung Internet"
        : Has(ua, "Firefox/") || Has(ua, "FxiOS") ? "Firefox"
        : Has(ua, "Chrome/") || Has(ua, "CriOS") ? "Chrome"
        : Has(ua, "Safari/") ? "Safari"
        : Has(ua, "curl/") ? "curl"
        : null;

    private static string? System(string ua) =>
        Has(ua, "iPhone") || Has(ua, "iPad") ? "iOS"
        : Has(ua, "Android") ? "Android"
        : Has(ua, "Windows") ? "Windows"
        : Has(ua, "Mac OS X") || Has(ua, "Macintosh") ? "macOS"
        : Has(ua, "CrOS") ? "ChromeOS"
        : Has(ua, "Linux") ? "Linux"
        : null;

    private static bool Has(string ua, string token) => ua.Contains(token, StringComparison.OrdinalIgnoreCase);
}
