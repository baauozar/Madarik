using System.Text.RegularExpressions;

namespace Madarik.Infrastructure.BackgroundJobs;

/// <summary>
/// Builds the text stored in OutboxMessage.Error: the exception type plus a short, single-line, scrubbed reason.
/// Raw exception text can carry recipient addresses, links with tokens, SMTP replies, hostnames and connection strings.
/// The scrub is best-effort pattern matching, not a guarantee: it hides the common shapes, and the full exception
/// still goes to the server log.
/// </summary>
public static class OutboxErrorText
{
    public const int MaxLength = 300;

    // Longer lines are cut before any regex runs, so a huge message cannot make the matching slow.
    private const int MaxScrubInput = 1000;

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(200);

    // key=value or key: value pairs that usually hold secrets (connection strings, SMTP auth). The whole value goes:
    // a quoted value (it may hold spaces, ; or ,), "Bearer x" / "Basic x", or an unquoted value. After "=" an unquoted
    // value ends at ; , or whitespace, so "Password=Sup3r;Secret!" keeps ";Secret!" (text after the first ; is not
    // ours to guess). After ":" it runs to the next ; or , because "password: my pass" has no other delimiter.
    // "user id" and "uid" match only as whole words, so "guid: ..." is untouched.
    private static readonly Regex SecretPair = new(
        """(?<k>password|pwd|passwd|secret|token|api[-_ ]?key|access[-_ ]?key|(?<![a-z0-9])(?:user id|uid)(?![a-z0-9])|authorization|bearer)(?:\s*=\s*(?:"[^"]*"|'[^']*'|(?:bearer|basic)\s+[^;,\s]+|[^;,\s]+)|\s*:\s*(?:"[^"]*"|'[^']*'|(?:bearer|basic)\s+[^;,\s]+|[^;,]+))""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex Url = new(
        @"\b[a-z][a-z0-9+.\-]{1,15}://\S+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex Email = new(
        @"[^\s<>""'(),;:]+@[^\s<>""'(),;:]+",
        RegexOptions.CultureInvariant, MatchTimeout);

    // IPv4 (optional port), IPv6 (4 to 8 groups) and lowercase dotted names ending in a common domain suffix, with an
    // optional port. Capitalised dotted names such as System.Net.Mail are left alone. Fragile by nature: a host with
    // an unusual suffix is not recognised.
    private static readonly Regex Host = new(
        @"\b\d{1,3}(?:\.\d{1,3}){3}(?::\d{1,5})?\b"
        + @"|\[?(?:[0-9a-f]{1,4}:){3,7}[0-9a-f]{1,4}\]?"
        + @"|(?-i:(?<![A-Za-z0-9.\-])(?:[a-z0-9\-]+\.)+(?:com|net|org|io|edu|gov|local|test|invalid|internal|lan|dev|app|me|info)(?::\d{1,5})?(?![A-Za-z0-9\-]))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);

    // Long unbroken runs look like tokens, keys or hashes.
    private static readonly Regex LongToken = new(
        @"[A-Za-z0-9_\-+/=.]{24,}",
        RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.CultureInvariant, MatchTimeout);

    public static string From(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return Compose(exception.GetType().Name, exception.Message);
    }

    public static string Compose(string typeName, string? message)
    {
        var reason = Scrub(message);
        var text = reason.Length == 0 ? typeName : $"{typeName}: {reason}";
        return text.Length <= MaxLength ? text : text[..MaxLength];
    }

    public static string Scrub(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return string.Empty;

        try
        {
            // First line only: later lines are stack traces or server banners.
            var line = message.Trim().Split('\n', 2)[0].Trim('\r', ' ');
            if (line.Length > MaxScrubInput)
                line = line[..MaxScrubInput];
            line = SecretPair.Replace(line, "${k}=[redacted]");
            line = Url.Replace(line, "[url]");
            line = Email.Replace(line, "[email]");
            line = Host.Replace(line, "[host]");
            line = LongToken.Replace(line, "[token]");
            return Whitespace.Replace(line, " ").Trim();
        }
        catch (RegexMatchTimeoutException)
        {
            return "[unreadable]";
        }
    }
}
