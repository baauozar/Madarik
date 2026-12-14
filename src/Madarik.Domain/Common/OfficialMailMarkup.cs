using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Madarik.Domain.Common;

/// <summary>Why a composed body cannot be sent (each maps to one field error).</summary>
public enum OfficialMailMarkupProblem
{
    None = 0,
    Empty,
    TooLong,
    DirectionControl,
    UnsafeLink
}

/// <summary>The inline styles an email needs (mail clients drop stylesheets); null parts write no style attribute.</summary>
public sealed record OfficialMailStyles(
    string? Paragraph = null,
    string? Heading = null,
    string? List = null,
    string? ListItem = null,
    string? Link = null);

/// <summary>
/// The small markup of an official email body, rendered to HTML from a fixed whitelist.
/// The only formats: "# " heading line, **bold**, "- " bulleted list, "1. " numbered list and [text](address) link.
/// Safe by construction: link addresses are set aside first, every other piece of text is HTML-encoded, and only then
/// are the tags of the whitelist written, so typed or pasted HTML always shows as text. A link is https:// or a
/// bare-address mailto: only. Pure: the email layout and the student's thread page use the same renderer.
/// </summary>
public static partial class OfficialMailMarkup
{
    public const int MinLength = 1;
    public const int MaxLength = 5000;

    private const int RegexTimeoutMs = 250;
    private const int MaxMailtoLength = 254;

    // A placeholder for a link set aside; typed copies of it are removed from the input first.
    private const char Mark = (char)1;

    [GeneratedRegex(@"\[([^\]\n]{1,200})\]\(([^\s)]{1,500})\)", RegexOptions.None, RegexTimeoutMs)]
    private static partial Regex LinkRx();

    // Bold needs text on both inner edges ("** x **" stays as typed) and never spans a link placeholder's edge.
    [GeneratedRegex(@"\*\*(?=\S)(.+?)(?<=\S)\*\*", RegexOptions.None, RegexTimeoutMs)]
    private static partial Regex BoldRx();

    [GeneratedRegex(@"^\d{1,3}\.\s+", RegexOptions.None, RegexTimeoutMs)]
    private static partial Regex OrderedRx();

    // The site's strict address rule (ContentRules.StrictEmail): no URL or HTML metacharacters, so no ?subject=, cc= or body=.
    [GeneratedRegex(@"^[^\s@?&=#%/\\<>""'():;,]+@[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?)*\.[A-Za-z]{2,}$", RegexOptions.None, RegexTimeoutMs)]
    private static partial Regex BareAddressRx();

    /// <summary>The first reason the body cannot be sent, or <see cref="OfficialMailMarkupProblem.None"/>.</summary>
    public static OfficialMailMarkupProblem Check(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return OfficialMailMarkupProblem.Empty;
        if (text.Length > MaxLength)
            return OfficialMailMarkupProblem.TooLong;
        if (DirectionControls.AnyIn(text))
            return OfficialMailMarkupProblem.DirectionControl;

        try
        {
            foreach (Match link in LinkRx().Matches(Normalize(text)))
            {
                if (!IsAllowedLinkTarget(link.Groups[2].Value))
                    return OfficialMailMarkupProblem.UnsafeLink;
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return OfficialMailMarkupProblem.UnsafeLink;   // fail closed: a body that cannot be checked is not sent
        }

        return OfficialMailMarkupProblem.None;
    }

    /// <summary>https:// with a host and no user part, or mailto: with exactly one bare address. Anything else is refused.</summary>
    public static bool IsAllowedLinkTarget(string? target)
    {
        if (string.IsNullOrEmpty(target) || target.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c == '\\' || DirectionControls.IsRefused(c)))
            return false;

        if (target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return Uri.TryCreate(target, UriKind.Absolute, out var uri)
                   && uri.Scheme == Uri.UriSchemeHttps
                   && uri.Host.Length > 0
                   && uri.UserInfo.Length == 0;
        }

        if (target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
        {
            var address = target["mailto:".Length..];
            try
            {
                return address.Length <= MaxMailtoLength && BareAddressRx().IsMatch(address);
            }
            catch (RegexMatchTimeoutException)
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>
    /// The body as HTML. A link whose address is not allowed is shown as the typed text, never as a link (the validator
    /// refuses such a body before it is stored; this keeps an unchecked body harmless too).
    /// </summary>
    /// <param name="headingLevel">The tag of a "# " line, 2 to 6 (2 in an email, under its title).</param>
    public static string ToHtml(string? text, OfficialMailStyles? styles = null, int headingLevel = 2)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        styles ??= new OfficialMailStyles();
        var heading = "h" + Math.Clamp(headingLevel, 2, 6);
        var html = new StringBuilder();
        var paragraph = new List<string>();
        string? listTag = null;

        void FlushParagraph()
        {
            if (paragraph.Count == 0) return;
            Open(html, "p", styles.Paragraph).Append(string.Join("<br>", paragraph)).Append("</p>");
            paragraph.Clear();
        }
        void CloseList()
        {
            if (listTag is null) return;
            html.Append("</").Append(listTag).Append('>');
            listTag = null;
        }
        void ListItem(string tag, string content)
        {
            FlushParagraph();
            if (listTag != tag)
            {
                CloseList();
                Open(html, tag, styles.List);
                listTag = tag;
            }
            Open(html, "li", styles.ListItem).Append(Inline(content, styles)).Append("</li>");
        }

        foreach (var line in Normalize(text).Split('\n').Select(raw => raw.Trim()))
        {
            if (line.Length == 0)
            {
                FlushParagraph();
                CloseList();
                continue;
            }

            if (line.StartsWith("# ", StringComparison.Ordinal))
            {
                FlushParagraph();
                CloseList();
                Open(html, heading, styles.Heading).Append(Inline(line[2..].Trim(), styles)).Append("</").Append(heading).Append('>');
                continue;
            }

            if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("• ", StringComparison.Ordinal))
            {
                ListItem("ul", line[2..].Trim());
                continue;
            }

            var ordered = MatchOrdered(line);
            if (ordered > 0)
            {
                ListItem("ol", line[ordered..].Trim());
                continue;
            }

            CloseList();
            paragraph.Add(Inline(line, styles));
        }

        FlushParagraph();
        CloseList();
        return html.ToString();
    }

    /// <summary>Line ends in one form, and the placeholder character removed so typed text can never stand in for a link.</summary>
    private static string Normalize(string text)
        => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace(Mark.ToString(), string.Empty, StringComparison.Ordinal);

    private static int MatchOrdered(string line)
    {
        try
        {
            var match = OrderedRx().Match(line);
            return match.Success ? match.Length : 0;
        }
        catch (RegexMatchTimeoutException)
        {
            return 0;
        }
    }

    private static StringBuilder Open(StringBuilder html, string tag, string? style)
    {
        html.Append('<').Append(tag);
        if (!string.IsNullOrEmpty(style))
            html.Append(" style=\"").Append(WebUtility.HtmlEncode(style)).Append('"');
        return html.Append('>');
    }

    private static string Inline(string text, OfficialMailStyles styles)
    {
        try
        {
            return FormatInline(text, styles);
        }
        catch (RegexMatchTimeoutException)
        {
            return WebUtility.HtmlEncode(text);
        }
    }

    private static string FormatInline(string text, OfficialMailStyles styles)
    {
        // 1. Links are set aside before anything else runs, so a mark inside an address can never change a tag.
        var anchors = new List<string>();
        var withMarks = LinkRx().Replace(text, link =>
        {
            var target = link.Groups[2].Value;
            if (!IsAllowedLinkTarget(target))
                return link.Value;   // shown as the typed text (encoded below)

            var anchor = new StringBuilder("<a href=\"").Append(WebUtility.HtmlEncode(target)).Append('"');
            if (!string.IsNullOrEmpty(styles.Link))
                anchor.Append(" style=\"").Append(WebUtility.HtmlEncode(styles.Link)).Append('"');
            anchor.Append(" target=\"_blank\" rel=\"noopener noreferrer\">")
                .Append(Bold(WebUtility.HtmlEncode(link.Groups[1].Value)))
                .Append("</a>");
            anchors.Add(anchor.ToString());
            return $"{Mark}{anchors.Count - 1}{Mark}";
        });

        // 2. Everything else is encoded, then bold runs over the encoded text (a link is one unit to it).
        var html = Bold(WebUtility.HtmlEncode(withMarks));

        // 3. The links go back in.
        for (var i = 0; i < anchors.Count; i++)
            html = html.Replace($"{Mark}{i}{Mark}", anchors[i], StringComparison.Ordinal);
        return html;
    }

    private static string Bold(string encoded) => BoldRx().Replace(encoded, "<strong>$1</strong>");
}
