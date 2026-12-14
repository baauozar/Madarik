using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Html;

namespace Madarik.WebUI.Formatting;

/// <summary>
/// Latin names and numbers inside Arabic text, each in its own &lt;bdi&gt;: «وإطار EF Core 10،» broke so
/// that «10،» started its own line, and the Arabic comma jumped to the wrong side of a Latin run. English pages are
/// returned as encoded text, unchanged. The runs do not wrap inside (.latin), so «EF Core 10» stays on one line.
/// </summary>
public static partial class BidiText
{
    // A run starts with a Latin letter, a digit or a dot before one (.NET), may hold spaces and . + # / - _ inside, and
    // ends on a letter, digit, + or #, so the punctuation after it stays Arabic.
    // Both patterns run on stored user text, so each has a match timeout (security-mvc C: ReDoS); a timeout falls back
    // to the encoded text without isolation, never to raw input.
    [GeneratedRegex(@"\.?[A-Za-z0-9](?:[A-Za-z0-9 .+#/_%:-]*[A-Za-z0-9+#%])?", RegexOptions.None, matchTimeoutMilliseconds: 100)]
    private static partial Regex LatinRun();

    [GeneratedRegex(@"(<[^>]*>|&#?\w+;)", RegexOptions.None, matchTimeoutMilliseconds: 100)]
    private static partial Regex TagOrEntity();

    /// <summary>
    /// The same isolation for text that is already encoded HTML (RichText output): only the text between tags and
    /// entities is touched, so attributes such as href are never altered. Returns the input unchanged on English pages.
    /// </summary>
    public static string IsolateInHtml(string html) => IsolateInHtml(html, TagOrEntity(), LatinRun());

    // The patterns are parameters so a test can pass ones with a tiny timeout and reach the fallback below.
    internal static string IsolateInHtml(string html, Regex tagOrEntity, Regex latinRun)
    {
        if (!CultureFormatter.IsRtl || html.Length == 0) return html;
        try
        {
            var parts = tagOrEntity.Split(html);
            for (var i = 0; i < parts.Length; i++)
            {
                // Split with a capture group puts the tags and entities at the odd positions.
                if (i % 2 == 1) continue;
                parts[i] = latinRun.Replace(parts[i], m => $"{OpenTag(m.Value)}{m.Value}</bdi>");
            }
            return string.Concat(parts);
        }
        catch (RegexMatchTimeoutException)
        {
            // The input is already encoded HTML: returned as it came, the same as on an English page.
            return html;
        }
    }

    // A name or a number stays on one line; a whole English sentence inside Arabic text must wrap, or it widens the page.
    public const int LongRunLength = 28;

    internal static string ClassFor(string run) => run.Length > LongRunLength ? "latin latin--long" : "latin";

    // dir="ltr", not the bdi's own guess from the first strong letter: a run that starts or ends with punctuation (.NET,
    // C#, C++) keeps the dot and the signs on the Latin side whatever surrounds it.
    internal static string OpenTag(string run) => $"<bdi dir=\"ltr\" class=\"{ClassFor(run)}\">";

    public static IHtmlContent Isolate(string? text)
        => string.IsNullOrEmpty(text) ? HtmlString.Empty : new HtmlString(IsolatedHtml(text));

    /// <summary>
    /// A person's name (or a typed search term) for the slot of a localized sentence (IHtmlLocalizer): wrapped in its own
    /// &lt;bdi&gt; on every page, so «Welcome back, عبد الله» or «أهلاً بعودتك، John» keeps the comma on the sentence's side.
    /// </summary>
    public static IHtmlContent Name(string? text)
        => string.IsNullOrEmpty(text) ? HtmlString.Empty : new HtmlString($"<bdi>{IsolatedHtml(text)}</bdi>");

    /// <summary>
    /// Text that is Arabic whatever the page language (a field of the Arabic profile shown on an English page): Latin
    /// runs are isolated the same way as on an Arabic page.
    /// </summary>
    public static IHtmlContent IsolateArabicField(string? text)
        => string.IsNullOrEmpty(text) ? HtmlString.Empty : new HtmlString(IsolatedHtml(text, always: true));

    /// <summary>
    /// Text that is English whatever the page language (a field of the English profile shown on an Arabic page): one
    /// encoded left-to-right run in its own &lt;bdi&gt;, so its punctuation never moves to the Arabic side.
    /// </summary>
    public static IHtmlContent IsolateEnglishField(string? text)
        => string.IsNullOrEmpty(text)
            ? HtmlString.Empty
            : new HtmlString($"<bdi dir=\"ltr\">{WebUtility.HtmlEncode(text)}</bdi>");

    private static string IsolatedHtml(string text, bool always = false) => IsolatedHtml(text, always, LatinRun());

    internal static string IsolatedHtml(string text, bool always, Regex latinRun)
    {
        if (!always && !CultureFormatter.IsRtl) return WebUtility.HtmlEncode(text);

        try
        {
            // Matched on the raw text and encoded piece by piece: matching the encoded text would split entities (&amp;).
            var html = new StringBuilder(text.Length + 32);
            var last = 0;
            foreach (Match m in latinRun.Matches(text))
            {
                html.Append(WebUtility.HtmlEncode(text[last..m.Index]))
                    .Append(OpenTag(m.Value)).Append(WebUtility.HtmlEncode(m.Value)).Append("</bdi>");
                last = m.Index + m.Length;
            }
            html.Append(WebUtility.HtmlEncode(text[last..]));
            return html.ToString();
        }
        catch (RegexMatchTimeoutException)
        {
            // Without isolation the Latin runs may draw out of order, but the text stays encoded.
            return WebUtility.HtmlEncode(text);
        }
    }
}
