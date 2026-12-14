using AngleSharp.Html.Parser;
using Madarik.Domain.Entities;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// Blog HTML was sanitized only when saved, so a post stored before a sanitizer rule existed (rel=opener on a new-tab link)
/// kept serving it. The article page now sanitizes the stored body again before it is shown.
/// </summary>
public sealed class StoredBlogHtmlIsSanitizedWhenShownTests(TestSite site) : IClassFixture<TestSite>
{
    [Fact]
    public async Task BlogDetails_AStoredPostWithRelOpener_IsServedWithNoopenerNoreferrer()
    {
        var slug = $"stored-html-{Guid.NewGuid():N}";
        const string Body = "<p>Read <a href=\"https://example.com/\" target=\"_blank\" rel=\"opener\">this</a>.</p>"
                            + "<script>alert(1)</script>";
        using (var scope = site.Services.CreateScope())
        {
            // Written straight to the database, past the command that sanitizes on save.
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var category = new Category($"Blog {slug}", "مدونة", $"blog-{slug}");
            db.AddRange(category, new BlogPost("Old post", "مقال قديم", slug, "Excerpt", "مقتطف", Body, Body, "/c.jpg", category.Id, "Author"));
            await db.SaveChangesAsync();
        }

        using var visitor = site.Visitor().InEnglish();
        var html = await visitor.GetStringAsync($"/blog/{slug}");

        var document = await new HtmlParser().ParseDocumentAsync(html);
        var prose = document.QuerySelector(".prose")!;
        Assert.Equal("noopener noreferrer", prose.QuerySelector("a[href='https://example.com/']")!.GetAttribute("rel"));
        Assert.Empty(prose.QuerySelectorAll("script"));
        Assert.DoesNotContain("alert(1)", prose.InnerHtml, StringComparison.Ordinal);
    }
}
