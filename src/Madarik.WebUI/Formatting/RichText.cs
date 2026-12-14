using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Html;

namespace Madarik.WebUI.Formatting;

/// <summary>
/// Safe text formatting (simplified Markdown) for dashboard fields: description, biography, announcements.
/// Safe by construction: the whole text is encoded first (HtmlEncode) and then a limited set of rules is applied, so no tag can be injected.
/// Links: http/https or an internal path only. Old plain text is shown as it was (paragraphs and lines).
/// Supported: **bold**, *italic*, `code`, [text](link), "# " heading, "## " subheading, "- " list, "1. " numbered list, "> " quote, and ``` code blocks.
/// The in-browser editor (Scripts/editor.js) uses the same rules for the preview.
/// </summary>
public static partial class RichText
{
    // Timeouts: lazy patterns over a 64 KB field can backtrack quadratically (e.g. "*a *a *a ..."). On timeout the line is
    // shown as plain encoded text (see Inline) instead of failing the page.
    private const int RegexTimeoutMs = 250;

    [GeneratedRegex(@"`([^`\n]+)`", RegexOptions.None, RegexTimeoutMs)] private static partial Regex CodeRx();
    [GeneratedRegex(@"\*\*(.+?)\*\*", RegexOptions.None, RegexTimeoutMs)] private static partial Regex BoldRx();
    [GeneratedRegex(@"(?<![\*\w])\*(?!\s)(.+?)(?<!\s)\*(?!\*)", RegexOptions.None, RegexTimeoutMs)] private static partial Regex ItalicRx();
    // Internal links: "/x" only. "//x" and "/\x" are treated by browsers as links to another site, so neither the second
    // character nor the rest of the URL may contain a backslash.
    [GeneratedRegex(@"\[([^\]\n]{1,200})\]\(((?:https?://|/(?![/\\]))[^\s)\\]{1,500})\)", RegexOptions.None, RegexTimeoutMs)] private static partial Regex LinkRx();
    [GeneratedRegex(@"^\d{1,3}\.\s+", RegexOptions.None, RegexTimeoutMs)] private static partial Regex OrderedRx();

    /// <param name="subheadingLevel">The heading level "## " becomes ("# " is one level above). The default 4 suits text under an h2 and
    /// an h3 section title (blog, announcements); a page that renders it right under an h2 passes 3 so no level is skipped.</param>
    public static IHtmlContent ToHtml(string? text, int subheadingLevel = 4) => new HtmlString(Render(text, subheadingLevel));

    public static string Render(string? text, int subheadingLevel = 4)
    {
        subheadingLevel = Math.Clamp(subheadingLevel, 3, 6);
        var h2 = subheadingLevel; // "## "
        var h1 = subheadingLevel - 1; // "# "
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var html = new StringBuilder();
        var paragraph = new List<string>();
        string? listTag = null;
        var inCode = false;
        var code = new StringBuilder();

        void FlushParagraph()
        {
            if (paragraph.Count == 0) return;
            html.Append("<p>").Append(string.Join("<br>", paragraph)).Append("</p>");
            paragraph.Clear();
        }
        void CloseList()
        {
            if (listTag is null) return;
            html.Append("</").Append(listTag).Append('>');
            listTag = null;
        }
        void OpenList(string tag)
        {
            if (listTag == tag) return;
            CloseList();
            html.Append('<').Append(tag).Append('>');
            listTag = tag;
        }

        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();

            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                if (inCode)
                {
                    html.Append("<pre><code>").Append(WebUtility.HtmlEncode(code.ToString().TrimEnd('\n'))).Append("</code></pre>");
                    code.Clear();
                    inCode = false;
                }
                else
                {
                    FlushParagraph(); CloseList();
                    inCode = true;
                }
                continue;
            }
            if (inCode) { code.Append(raw).Append('\n'); continue; }

            var trimmed = line.TrimStart();
            if (trimmed.Length == 0) { FlushParagraph(); CloseList(); continue; }

            if (trimmed.StartsWith("## ", StringComparison.Ordinal))
            { FlushParagraph(); CloseList(); html.Append("<h").Append(h2).Append('>').Append(Inline(trimmed[3..])).Append("</h").Append(h2).Append('>'); continue; }
            if (trimmed.StartsWith("# ", StringComparison.Ordinal))
            { FlushParagraph(); CloseList(); html.Append("<h").Append(h1).Append('>').Append(Inline(trimmed[2..])).Append("</h").Append(h1).Append('>'); continue; }
            if (trimmed.StartsWith("> ", StringComparison.Ordinal) || trimmed == ">")
            { FlushParagraph(); CloseList(); html.Append("<blockquote>").Append(Inline(trimmed.TrimStart('>').TrimStart())).Append("</blockquote>"); continue; }
            if (trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed.StartsWith("• ", StringComparison.Ordinal))
            { FlushParagraph(); OpenList("ul"); html.Append("<li>").Append(Inline(trimmed[2..])).Append("</li>"); continue; }
            var ordered = OrderedRx().Match(trimmed);
            if (ordered.Success)
            { FlushParagraph(); OpenList("ol"); html.Append("<li>").Append(Inline(trimmed[ordered.Length..])).Append("</li>"); continue; }

            CloseList();
            paragraph.Add(Inline(line.Trim()));
        }

        if (inCode)
            html.Append("<pre><code>").Append(WebUtility.HtmlEncode(code.ToString().TrimEnd('\n'))).Append("</code></pre>");
        FlushParagraph();
        CloseList();
        return html.ToString();
    }

    /// <summary>Plain text without formatting symbols (for cards, meta description, JSON-LD).</summary>
    public static string ToPlain(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;
        var timeout = TimeSpan.FromMilliseconds(RegexTimeoutMs);
        try
        {
            var s = LinkRx().Replace(text, "$1");
            s = s.Replace("**", string.Empty).Replace("```", string.Empty).Replace("`", string.Empty);
            s = Regex.Replace(s, @"(?m)^\s*(#{1,2}|>|-|•|\d{1,3}\.)\s+", string.Empty, RegexOptions.None, timeout);
            s = Regex.Replace(s, @"(?<![\*\w])\*(?!\s)(.+?)(?<!\s)\*", "$1", RegexOptions.None, timeout);
            return Regex.Replace(s, @"\s+", " ", RegexOptions.None, timeout).Trim();
        }
        catch (RegexMatchTimeoutException)
        {
            return text.Trim();
        }
    }

    private static string Inline(string text)
    {
        try
        {
            return FormatInline(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return WebUtility.HtmlEncode(text);
        }
    }

    private static string FormatInline(string text)
    {
        // The placeholder marks are removed from the input so typed text can never stand in for a code span or a link address.
        var encoded = WebUtility.HtmlEncode(text.Replace("\u0001", string.Empty).Replace("\u0002", string.Empty));
        // Code first so the stars inside it are not formatted
        var codes = new List<string>();
        encoded = CodeRx().Replace(encoded, m => { codes.Add(m.Groups[1].Value); return $"\u0001{codes.Count - 1}\u0001"; });
        // Link addresses are set aside too: "*" is legal in a URL, and bold/italic used to put <strong> inside href.
        var hrefs = new List<string>();
        encoded = LinkRx().Replace(encoded, m =>
        {
            hrefs.Add(m.Groups[2].Value);
            return $"<a href=\"\u0002{hrefs.Count - 1}\u0002\" rel=\"nofollow noopener\" target=\"_blank\">{m.Groups[1].Value}</a>";
        });
        encoded = BoldRx().Replace(encoded, "<strong>$1</strong>");
        encoded = ItalicRx().Replace(encoded, "<em>$1</em>");
        for (var i = 0; i < codes.Count; i++)
            encoded = encoded.Replace($"\u0001{i}\u0001", $"<code>{codes[i]}</code>");
        for (var i = 0; i < hrefs.Count; i++)
        {
            // A code span inside an address goes back as the typed backticks, never as a tag.
            var href = hrefs[i];
            for (var c = 0; c < codes.Count; c++)
                href = href.Replace($"\u0001{c}\u0001", $"`{codes[c]}`");
            encoded = encoded.Replace($"\u0002{i}\u0002", href);
        }
        // Arabic pages: Latin names at the end of a sentence («... باستخدام .NET.») keep their own direction.
        return BidiText.IsolateInHtml(encoded);
    }
}
