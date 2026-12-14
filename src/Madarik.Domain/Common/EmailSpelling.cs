using System.Globalization;
using System.Text;

namespace Madarik.Domain.Common;

/// <summary>
/// The spellings of an email address that the site treats as one.
/// <para>
/// <see cref="Canonical"/> is the address as the database matches it: compatibility forms fold (full-width "ａ" becomes
/// "a"), invisible format characters (zero-width space, U+FEFF, ZWJ) and surrounding spaces go, and the result is
/// normalised once more, because removing a ZWJ can leave a decomposed letter ("e" + U+0301) that Identity's own
/// normaliser composes again. Sign-in looks the account up with it, and the sign-in counter and per-address throttles key
/// on it, so every spelling the database folds to one row is also one key.
/// </para>
/// <para>
/// <see cref="Mailbox"/> goes further, to the inbox a message lands in: case, a "+tag" at the providers known to treat it
/// as a sub-address, and, at Gmail, dots and the googlemail.com alias. Two different accounts can share one mailbox
/// ("sara+1@gmail.com" and "sara+2@gmail.com"), so it is used only to
/// limit how much mail one inbox receives, never to find, match or count an account.
/// </para>
/// </summary>
public static class EmailSpelling
{
    /// <summary>
    /// Providers where "name+tag" is documented to deliver to "name". Elsewhere "+" is an ordinary character: at a company
    /// domain "a+b@corp" can be another person's inbox, and folding it would let one use up the other's mail seat.
    /// Microsoft's regional domains are the same service as outlook.com. Yahoo is left out: it uses "-" disposable
    /// addresses, not "+", so a "+" there is part of another address.
    /// </summary>
    private static readonly HashSet<string> PlusAddressingProviders = new(StringComparer.Ordinal)
    {
        "gmail.com", "googlemail.com",
        "outlook.com", "hotmail.com", "live.com", "msn.com",
        "outlook.sa", "outlook.fr", "outlook.de", "outlook.it", "outlook.es", "outlook.co.uk", "outlook.com.au",
        "hotmail.co.uk", "hotmail.fr", "hotmail.de", "hotmail.it", "hotmail.es", "hotmail.ca", "hotmail.com.au",
        "live.co.uk", "live.fr", "live.de", "live.it", "live.ca", "live.com.au",
        "icloud.com", "me.com", "mac.com",
        "proton.me", "protonmail.com", "protonmail.ch", "pm.me",
        "fastmail.com",
    };

    public static string Canonical(string? typed)
    {
        var folded = (typed ?? string.Empty).Normalize(NormalizationForm.FormKC);
        var kept = new StringBuilder(folded.Length);
        foreach (var c in folded)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.Format)
                kept.Append(c);
        }
        return kept.ToString().Normalize(NormalizationForm.FormKC).Trim();
    }

    public static string Mailbox(string? email)
    {
        var canonical = Canonical(email).ToLowerInvariant();
        var at = canonical.LastIndexOf('@');
        if (at <= 0 || at == canonical.Length - 1)
            return canonical;

        var local = canonical[..at];
        var domain = canonical[(at + 1)..];
        var plus = local.IndexOf('+');
        if (plus > 0 && PlusAddressingProviders.Contains(domain))
            local = local[..plus];

        if (domain is "gmail.com" or "googlemail.com")
        {
            local = local.Replace(".", string.Empty, StringComparison.Ordinal);
            domain = "gmail.com";
        }

        return local + "@" + domain;
    }
}
