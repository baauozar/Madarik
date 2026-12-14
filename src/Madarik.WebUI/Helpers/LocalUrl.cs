using System.Text;

namespace Madarik.WebUI.Helpers;

/// <summary>
/// Makes an own-site URL safe to put in a Location header: Kestrel refuses non-ASCII there, and an Arabic slug or query
/// ("/courses/أساسيات") used to crash the language switch with "Invalid non-ASCII or control character in header".
/// Every character that is not plain URL ASCII (letters, digits, reserved and already-escaped parts) becomes its UTF-8
/// %XX bytes; existing %-escapes, "/ ? &amp; = # +" and the other reserved characters are left alone, so applying it twice
/// changes nothing.
/// </summary>
public static class LocalUrl
{
    private const string Kept = "-._~!$&'()*+,;=:@/?#[]%";

    public static string Encode(string url)
    {
        if (url.All(IsKept))
            return url;

        var sb = new StringBuilder(url.Length + 16);
        Span<byte> bytes = stackalloc byte[4];
        foreach (var rune in url.EnumerateRunes())
        {
            if (rune.IsAscii && IsKept((char)rune.Value))
            {
                sb.Append((char)rune.Value);
                continue;
            }
            var n = rune.EncodeToUtf8(bytes);
            for (var i = 0; i < n; i++)
                sb.Append('%').Append(bytes[i].ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    private static bool IsKept(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' || Kept.Contains(c);
}
