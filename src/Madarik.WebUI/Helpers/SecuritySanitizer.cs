using System.Net;
using System.Net.Sockets;

namespace Madarik.WebUI.Helpers;

public static class SecuritySanitizer
{
    private static readonly char[] FormulaTriggerChars = ['=', '+', '-', '@', '\t', '\r'];

    /// <summary>
    /// Characters a spreadsheet may split a line on. Excel set to a ';' list separator (de-DE, fr-FR...) splits the
    /// comma file on ';' too and ignores the quotes around a field that does not start the line, so text after any of
    /// these can become a cell of its own.
    /// </summary>
    private static readonly char[] PossibleSeparators = [';', ',', '\t', '\r', '\n', '|'];

    public static string SafeCsvCell(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return "\"\"";

        var cleaned = NeutralizeAfterSeparators(input.Trim()).Replace("\"", "\"\"");

        var firstNotQuote = cleaned.TrimStart('"');
        if (firstNotQuote.Length > 0 && FormulaTriggerChars.Contains(firstNotQuote[0]))
        {
            cleaned = "'" + cleaned;
        }

        return $"\"{cleaned}\"";
    }

    /// <summary>
    /// A formula character right after a possible separator gets a leading apostrophe, like the first character does.
    /// Quotes and spaces between the separator and the formula character are skipped over: a field Excel reads as
    /// <c>"=X</c> or <c> =X</c> after it splits the cell is still a formula.
    /// </summary>
    private static string NeutralizeAfterSeparators(string value)
    {
        if (value.IndexOfAny(PossibleSeparators) < 0)
            return value;

        var sb = new System.Text.StringBuilder(value.Length + 8);
        var afterSeparator = false;
        foreach (var c in value)
        {
            if (afterSeparator && FormulaTriggerChars.Contains(c))
                sb.Append('\'');
            sb.Append(c);
            if (PossibleSeparators.Contains(c))
                afterSeparator = true;
            else if (c is not ('"' or ' '))
                afterSeparator = false;
        }
        return sb.ToString();
    }

    public static string GetClientIp(HttpContext? context)
    {
        if (context is null)
            return "127.0.0.1";

        var remoteIp = context.Connection.RemoteIpAddress?.ToString();
        if (!string.IsNullOrWhiteSpace(remoteIp) && remoteIp != "::1")
            return remoteIp;

        return "127.0.0.1";
    }

    /// <summary>
    /// The key that partitions rate limits by address: IPv4 as is, and IPv6 by its first 64 bits. A single device usually owns a whole /64 network,
    /// so partitioning by the full address gave it a new bucket for every address it picked.
    /// </summary>
    public static string GetRateLimitPartition(HttpContext? context)
    {
        var address = context?.Connection.RemoteIpAddress;
        if (address is null)
            return "unknown";
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (address.AddressFamily != AddressFamily.InterNetworkV6)
            return address.ToString();

        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes).ToString() + "/64";
    }
}
