using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Madarik.Domain.Common;
using Madarik.Domain.Enums;
using Madarik.Domain.Events;
using Madarik.Infrastructure.Email;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// The official email body: a small markup rendered from a fixed whitelist,
/// HTML typed or pasted shown as text, links https:// or bare mailto: only, bidi overrides refused, and a layout of its
/// own that encodes every value and has a plain-text alternative.
/// </summary>
public sealed class OfficialMailIsRenderedFromAWhitelistTests
{
    private const string Site = "https://madarik.example";

    /// <summary>Every opened tag is closed in order (br is the only empty tag the renderer writes).</summary>
    private static void AssertWellNested(string html)
    {
        var open = new Stack<string>();
        foreach (Match tag in Regex.Matches(html, @"<(/?)([a-z0-9]+)\b[^>]*>"))
        {
            var name = tag.Groups[2].Value;
            if (name == "br")
                continue;
            if (tag.Groups[1].Value.Length == 0)
                open.Push(name);
            else
                Assert.Equal(name, open.Pop());
        }
        Assert.Empty(open);
    }

    [Fact]
    public void TheFiveFormats_AreTheOnlyTagsWritten()
    {
        var html = OfficialMailMarkup.ToHtml(
            "# Your refund\nHello **Sara**,\nthe order is refunded.\n\n- First\n- Second\n\n1. One\n2. Two\n\nSee [the policy](https://madarik.example/terms) or [write to us](mailto:team@madarik.example).");

        Assert.Equal(
            "<h2>Your refund</h2>" +
            "<p>Hello <strong>Sara</strong>,<br>the order is refunded.</p>" +
            "<ul><li>First</li><li>Second</li></ul>" +
            "<ol><li>One</li><li>Two</li></ol>" +
            "<p>See <a href=\"https://madarik.example/terms\" target=\"_blank\" rel=\"noopener noreferrer\">the policy</a> or " +
            "<a href=\"mailto:team@madarik.example\" target=\"_blank\" rel=\"noopener noreferrer\">write to us</a>.</p>",
            html);
        Assert.Equal(OfficialMailMarkupProblem.None, OfficialMailMarkup.Check("# Your refund\n[x](https://madarik.example)"));
    }

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("<b onmouseover=\"alert(1)\">hi</b>")]
    [InlineData("<a href=\"https://evil.example\">click</a>")]
    [InlineData("<img src=x onerror=alert(1)>")]
    [InlineData("# <iframe src=\"https://evil.example\"></iframe>")]
    [InlineData("- <style>body{display:none}</style>")]
    public void HtmlTypedOrPasted_IsShownAsText(string typed)
    {
        var html = OfficialMailMarkup.ToHtml(typed);

        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<b ", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<img", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<iframe", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<style", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<a ", html, StringComparison.Ordinal);
        Assert.Contains("&lt;", html, StringComparison.Ordinal);
        Assert.Equal(typed.TrimStart('#', '-', ' '), WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", string.Empty)));
        Assert.Equal(OfficialMailMarkupProblem.None, OfficialMailMarkup.Check(typed));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("JaVaScRiPt:alert(1)")]
    [InlineData("http://madarik.example")]
    [InlineData("HTTP://madarik.example")]
    [InlineData("data:text/html;base64,PHNjcmlwdD5hbGVydCgxKTwvc2NyaXB0Pg==")]
    [InlineData("//evil.example/path")]
    [InlineData("/relative/path")]
    [InlineData("vbscript:msgbox(1)")]
    [InlineData("ftp://madarik.example/file")]
    [InlineData("https://")]
    [InlineData("https://user:pass@evil.example")]
    [InlineData("https://madarik.example@evil.example")]
    [InlineData("https:\\\\evil.example")]
    [InlineData("mailto:")]
    [InlineData("mailto:team@madarik.example?cc=everyone@madarik.example")]
    [InlineData("mailto:team@madarik.example,other@madarik.example")]
    [InlineData("mailto:Team <team@madarik.example>")]
    [InlineData("mailto:team@madarik.example&body=hi")]
    [InlineData("tel:+966500000000")]
    public void ALinkThatIsNotHttpsOrABareMailto_IsRefused_AndNeverRendered(string target)
    {
        var body = $"Open [this]({target}) now.";

        Assert.False(OfficialMailMarkup.IsAllowedLinkTarget(target));
        var html = OfficialMailMarkup.ToHtml(body);
        Assert.DoesNotContain("<a", html, StringComparison.Ordinal);
        if (!target.Any(char.IsWhiteSpace))
            Assert.Equal(OfficialMailMarkupProblem.UnsafeLink, OfficialMailMarkup.Check(body));
    }

    [Theory]
    [InlineData("https://madarik.example")]
    [InlineData("HTTPS://madarik.example/courses?tab=1&page=2")]
    [InlineData("https://www.youtube.com/watch?v=abc")]
    [InlineData("mailto:team@madarik.example")]
    [InlineData("MAILTO:Team.Office@Madarik.example")]
    public void HttpsAndBareMailtoLinks_AreAllowed(string target)
    {
        Assert.True(OfficialMailMarkup.IsAllowedLinkTarget(target));
        Assert.Equal(OfficialMailMarkupProblem.None, OfficialMailMarkup.Check($"[open]({target})"));
        Assert.Contains($"href=\"{WebUtility.HtmlEncode(target)}\"", OfficialMailMarkup.ToHtml($"[open]({target})"), StringComparison.Ordinal);
    }

    [Fact]
    public void AQuoteInALinkAddress_CannotOpenANewAttribute()
    {
        var html = OfficialMailMarkup.ToHtml("[x](https://madarik.example/\"onmouseover=\"alert(1))");

        Assert.DoesNotContain("\"onmouseover", html, StringComparison.Ordinal);
        Assert.DoesNotContain("\" onmouseover", html, StringComparison.Ordinal);
        AssertWellNested(html);
    }

    [Fact]
    public void AMarkInsideALinkAddress_NeverBecomesATag()
    {
        var html = OfficialMailMarkup.ToHtml("[x](https://madarik.example/**y**/a) and **bold**");

        Assert.Contains("href=\"https://madarik.example/**y**/a\"", html, StringComparison.Ordinal);
        Assert.Contains("<strong>bold</strong>", html, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(html, "<strong>"));
    }

    [Theory]
    [InlineData(0x202A)]
    [InlineData(0x202B)]
    [InlineData(0x202C)]
    [InlineData(0x202D)]
    [InlineData(0x202E)]
    [InlineData(0x2066)]
    [InlineData(0x2067)]
    [InlineData(0x2068)]
    [InlineData(0x2069)]
    [InlineData(0x200E)]
    [InlineData(0x200F)]
    [InlineData(0x061C)]
    public void BidiOverrideAndEmbeddingCharacters_AreRefused(int code)
    {
        var body = "Pay at moc.elpmaxe" + (char)code + "@team";

        Assert.Equal(OfficialMailMarkupProblem.DirectionControl, OfficialMailMarkup.Check(body));
        Assert.False(OfficialMailMarkup.IsAllowedLinkTarget("https://madarik.example/" + (char)code));
    }

    [Fact]
    public void ArabicShapingJoiners_AreNotBidiControls()
        => Assert.Equal(OfficialMailMarkupProblem.None, OfficialMailMarkup.Check("می" + (char)0x200C + "خواهم و" + (char)0x200D + "ب"));

    [Theory]
    [InlineData(null, OfficialMailMarkupProblem.Empty)]
    [InlineData("", OfficialMailMarkupProblem.Empty)]
    [InlineData(" \n\t ", OfficialMailMarkupProblem.Empty)]
    [InlineData("x", OfficialMailMarkupProblem.None)]
    public void TheBodyIsOneTo5000Characters(string? text, OfficialMailMarkupProblem expected)
        => Assert.Equal(expected, OfficialMailMarkup.Check(text));

    [Fact]
    public void ABodyOver5000Characters_IsRefused()
    {
        Assert.Equal(OfficialMailMarkupProblem.None, OfficialMailMarkup.Check(new string('a', OfficialMailMarkup.MaxLength)));
        Assert.Equal(OfficialMailMarkupProblem.TooLong, OfficialMailMarkup.Check(new string('a', OfficialMailMarkup.MaxLength + 1)));
    }

    [Theory]
    [InlineData("**bold [link](https://madarik.example)**")]
    [InlineData("**a [b**](https://madarik.example) c")]
    [InlineData("**a **b** c**")]
    [InlineData("**unclosed bold")]
    [InlineData("closing only**")]
    [InlineData("[unclosed link](https://madarik.example")]
    [InlineData("[[nested](https://madarik.example)](https://madarik.example)")]
    [InlineData("- **item [x](https://a.example)\n1. **one**\n# **head [y](mailto:a@b.example)**")]
    [InlineData("****")]
    [InlineData("** **")]
    public void NestedOrUnclosedMarkup_AlwaysGivesWellNestedHtml(string text)
    {
        var html = OfficialMailMarkup.ToHtml(text);

        AssertWellNested(html);
        Assert.DoesNotMatch("<a [^>]*<", html);
    }

    [Fact]
    public void UnclosedMarks_StayAsTyped()
        => Assert.Equal("<p>**unclosed and [half](https://madarik.example</p>",
            OfficialMailMarkup.ToHtml("**unclosed and [half](https://madarik.example"));

    [Fact]
    public void ATypedPlaceholderCharacter_CannotStandInForALink()
    {
        var html = OfficialMailMarkup.ToHtml((char)1 + "0" + (char)1 + " [x](https://madarik.example)");

        Assert.Single(Regex.Matches(html, "<a "));
        Assert.DoesNotContain(((char)1).ToString(), html, StringComparison.Ordinal);
        Assert.StartsWith("<p>0 <a ", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Styles_AreWrittenOnEveryTag_WhenGiven()
    {
        var html = OfficialMailMarkup.ToHtml("# H\ntext\n- item\n[l](https://madarik.example)",
            new OfficialMailStyles("p-style", "h-style", "list-style", "li-style", "a-style"), headingLevel: 3);

        Assert.Contains("<h3 style=\"h-style\">H</h3>", html, StringComparison.Ordinal);
        Assert.Contains("<p style=\"p-style\">text</p>", html, StringComparison.Ordinal);
        Assert.Contains("<ul style=\"list-style\"><li style=\"li-style\">item</li></ul>", html, StringComparison.Ordinal);
        Assert.Contains("<a href=\"https://madarik.example\" style=\"a-style\"", html, StringComparison.Ordinal);
    }

    private const string HostileSubject = "Refund <img src=x onerror=alert(1)> & \"quoted\"";

    [Fact]
    public void TheLayout_EncodesTheSubjectTheBodyAndTheSiteAddress()
    {
        var html = EmailTemplates.RenderOfficialEmail(
            HostileSubject, "Hi <script>alert(1)</script>", MailLanguage.English, MailDirection.LeftToRight,
            "https://madarik.example/\"><script>alert(2)</script>");

        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img src=x", html, StringComparison.Ordinal);
        Assert.Contains("<title>Refund &lt;img src=x onerror=alert(1)&gt; &amp; &quot;quoted&quot;</title>", html, StringComparison.Ordinal);
        Assert.Contains(">Refund &lt;img src=x onerror=alert(1)&gt; &amp; &quot;quoted&quot;</h1>", html, StringComparison.Ordinal);
        Assert.Contains("href=\"https://madarik.example/&quot;&gt;&lt;script&gt;alert(2)&lt;/script&gt;\"", html, StringComparison.Ordinal);
        Assert.Contains("Hi &lt;script&gt;alert(1)&lt;/script&gt;", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(MailLanguage.Arabic, MailDirection.RightToLeft, "ar", "rtl", "فريق مَدارِك", "مع التحية،")]
    [InlineData(MailLanguage.English, MailDirection.LeftToRight, "en", "ltr", "The Madarik team", "Kind regards,")]
    [InlineData(MailLanguage.Arabic, MailDirection.LeftToRight, "ar", "ltr", "فريق مَدارِك", "مع التحية،")]
    [InlineData(MailLanguage.English, MailDirection.RightToLeft, "en", "rtl", "The Madarik team", "Kind regards,")]
    public void TheLayout_FollowsTheLanguageAndTheDirection_WithAFixedSignatureAndNoButton(
        MailLanguage language, MailDirection direction, string lang, string dir, string team, string closing)
    {
        var html = EmailTemplates.RenderOfficialEmail("Subject line", "Body text.", language, direction, Site);

        Assert.Contains($"<html lang=\"{lang}\" dir=\"{dir}\">", html, StringComparison.Ordinal);
        Assert.Contains(team, html, StringComparison.Ordinal);
        Assert.Contains(closing, html, StringComparison.Ordinal);
        Assert.Contains($"<a href=\"{Site}\" dir=\"ltr\"", html, StringComparison.Ordinal);
        Assert.Contains(">مدارك</strong>", html, StringComparison.Ordinal);
        Assert.Contains("cid:" + EmailTemplates.LogoContentId, html, StringComparison.Ordinal);
        // Its own layout: no action button, no "automated message, do not reply" line.
        Assert.DoesNotContain("bgcolor", html, StringComparison.Ordinal);
        Assert.DoesNotContain("do not reply", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("لا ترد", html, StringComparison.Ordinal);
        Assert.DoesNotContain("copy this link", html, StringComparison.OrdinalIgnoreCase);
        Assert.Single(Regex.Matches(html, "<a "));
    }

    [Fact]
    public void TheLayout_HasAPlainTextAlternative_WithTheWordsTheLinksAndTheSignature()
    {
        var html = EmailTemplates.RenderOfficialEmail(
            "About your order", "# Your refund\nThe order is **refunded**.\n\n- Course: C# basics\n\nRead [the terms](https://madarik.example/terms).",
            MailLanguage.English, MailDirection.LeftToRight, Site);

        var text = MailKitEmailSenderService.PlainText(html);

        Assert.DoesNotContain("<", text, StringComparison.Ordinal);
        Assert.Contains("About your order", text, StringComparison.Ordinal);
        Assert.Contains("Your refund", text, StringComparison.Ordinal);
        Assert.Contains("The order is refunded.", text, StringComparison.Ordinal);
        Assert.Contains("Course: C# basics", text, StringComparison.Ordinal);
        Assert.Contains("the terms: https://madarik.example/terms", text, StringComparison.Ordinal);
        Assert.Contains("The Madarik team", text, StringComparison.Ordinal);
        Assert.Contains(Site, text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Refund\r\nBcc: everyone@madarik.example")]
    [InlineData("Refund\nX-Injected: 1")]
    [InlineData("Refund\tdone")]
    public void AControlCharacterInTheSubject_IsRefusedBeforeAnythingIsQueued(string subject)
        => Assert.Throws<ArgumentException>(() => EmailTemplates.BuildOfficialEmail(
            "student@madarik.example", subject, "Body", MailLanguage.English, MailDirection.LeftToRight, Site, OutboxPriority.Normal));

    [Theory]
    [InlineData("student@madarik.example\r\nBcc: everyone@madarik.example")]
    [InlineData("student@madarik.example\n")]
    [InlineData("student@madarik.example\t")]
    public void AControlCharacterInTheAddress_IsRefusedBeforeAnythingIsQueued(string to)
        => Assert.Throws<ArgumentException>(() => EmailTemplates.BuildOfficialEmail(
            to, "Subject", "Body", MailLanguage.English, MailDirection.LeftToRight, Site, OutboxPriority.Normal));

    [Fact]
    public void AComposedEmail_IsQueuedWithItsPriorityAndRecipient()
    {
        var outbox = EmailTemplates.BuildOfficialEmail(
            "Student@Madarik.example", "About your order", "Hello **Sara**", MailLanguage.Arabic, MailDirection.RightToLeft, Site, OutboxPriority.High);

        Assert.Equal(OutboxPriority.High, outbox.Priority);
        Assert.Equal("student@madarik.example", outbox.Recipient);
        var evt = JsonSerializer.Deserialize<EmailRequestedDomainEvent>(outbox.ContentJson)!;
        Assert.Equal("About your order", evt.Subject);
        Assert.Contains("<strong>Sara</strong>", evt.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("dir=\"rtl\"", evt.HtmlBody, StringComparison.Ordinal);
    }
}
