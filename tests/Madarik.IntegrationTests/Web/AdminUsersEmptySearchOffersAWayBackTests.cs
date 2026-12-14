using AngleSharp.Html.Parser;
using Madarik.Domain.Constants;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Formatting;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// A search on /admin/users that found nobody showed only a small "No results" beside the Filter button. It now shows the
/// empty state with the term in its own &lt;bdi&gt; and a button that clears the search (audit item 19).
/// </summary>
public sealed class AdminUsersEmptySearchOffersAWayBackTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    [Theory]
    [InlineData("", "لا توجد حسابات تطابق بحثك", "مسح البحث", "/admin/users")]
    [InlineData("&culture=en", "No accounts match your search", "Clear search", "/admin/users?culture=en")]
    public async Task ASearchWithNoMatch_ShowsTheEmptyState_WithTheTermAndAClearButton(string culture, string title, string clear, string href)
    {
        using var admin = site.BrowserWithAccountClaims(await site.CreateUserAsync("Sara Nasser", "سارة ناصر"), AppRoles.Admin);
        var page = new HtmlParser().ParseDocument(await admin.GetStringAsync($"/admin/users?q=nobody-zz-{Guid.NewGuid():N}{culture}"));

        var empty = page.QuerySelector(".empty");
        Assert.NotNull(empty);
        Assert.Equal(title, empty!.QuerySelector(".empty__title")!.TextContent.Trim());
        Assert.StartsWith("nobody-zz-", empty.QuerySelector("p.muted bdi")!.TextContent, StringComparison.Ordinal);
        var button = empty.QuerySelector("a.btn")!;
        Assert.Equal(clear, button.TextContent.Trim());
        Assert.Equal(href, button.GetAttribute("href"));
        Assert.Contains("btn--ghost", button.ClassList);
        Assert.Null(page.QuerySelector("table"));
    }

    [Fact]
    public async Task ALongTerm_IsShortenedInTheSentence()
    {
        using var admin = site.BrowserWithAccountClaims(await site.CreateUserAsync("Sara Nasser", "سارة ناصر"), AppRoles.Admin);
        var term = string.Join(' ', Enumerable.Repeat("verylongword", 15));
        var page = new HtmlParser().ParseDocument(await admin.GetStringAsync($"/admin/users?q={Uri.EscapeDataString(term)}"));

        var shown = page.QuerySelector(".empty p.muted bdi")!.TextContent;
        Assert.True(shown.Length <= 60, shown);
        Assert.EndsWith("verylongword…", shown, StringComparison.Ordinal);
    }

    /// <summary>
    /// The term reaches the sentence through IHtmlLocalizer as BidiText.Name output (an IHtmlContent), which the localizer
    /// does not encode again: the term must already be encoded, and a closing bdi in it must stay text. The script term
    /// carries a tail because input sanitization drops a whole script block from the query: alone it would search for
    /// nothing and list every account, so the empty state (and the typed term) would never show.
    /// </summary>
    [Theory]
    [InlineData("<script>alert(1)</script>zz-nomatch", "")]
    [InlineData("<script>alert(1)</script>zz-nomatch", "&culture=en")]
    [InlineData("\"</bdi><img src=x onerror=alert(1)>", "")]
    [InlineData("\"</bdi><img src=x onerror=alert(1)>", "&culture=en")]
    [InlineData("a & b \u202E", "")]
    [InlineData("a & b \u202E", "&culture=en")]
    public async Task AMaliciousTerm_IsShownAsText_InsideItsOwnBdi(string term, string culture)
    {
        using var admin = site.BrowserWithAccountClaims(await site.CreateUserAsync("Sara Nasser", "سارة ناصر"), AppRoles.Admin);
        var html = await admin.GetStringAsync($"/admin/users?q={Uri.EscapeDataString(term)}{culture}");
        var page = new HtmlParser().ParseDocument(html);

        var empty = page.QuerySelector(".empty")!;
        Assert.Empty(empty.QuerySelectorAll("script, img"));
        var outer = Assert.Single(empty.QuerySelectorAll("p.muted > bdi"));
        Assert.Equal(SeoText.Cut(term, 60), outer.TextContent);

        // The sentence as the server wrote it, before any parser repairs it.
        var start = html.IndexOf("<p class=\"muted\">", html.IndexOf("class=\"empty", StringComparison.Ordinal), StringComparison.Ordinal);
        var raw = html[start..html.IndexOf("</p>", start, StringComparison.Ordinal)];
        Assert.DoesNotContain("<script", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img", raw, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(term.Contains('<') ? "&lt;" : "&amp;", raw, StringComparison.Ordinal);
    }

    /// <summary>The empty state reads the match count: a page number past the last page of a matching search shows the list.</summary>
    [Fact]
    public async Task APagePastTheEnd_OfAMatchingSearch_KeepsTheList()
    {
        var unique = $"Pagezz{Guid.NewGuid():N}";
        await site.CreateUserAsync(unique, "سارة ناصر");
        using var admin = site.BrowserWithAccountClaims(await site.CreateUserAsync("Sara Nasser", "سارة ناصر"), AppRoles.Admin);
        var page = new HtmlParser().ParseDocument(await admin.GetStringAsync($"/admin/users?q={unique}&page=99&culture=en"));

        Assert.Null(page.QuerySelector(".empty"));
        Assert.Contains(unique, page.QuerySelector("table tbody")!.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheFullList_KeepsTheTable()
    {
        using var admin = site.BrowserWithAccountClaims(await site.CreateUserAsync("Sara Nasser", "سارة ناصر"), AppRoles.Admin);
        var page = new HtmlParser().ParseDocument(await admin.GetStringAsync("/admin/users"));

        Assert.NotNull(page.QuerySelector("table"));
        Assert.Null(page.QuerySelector(".empty"));
    }
}
