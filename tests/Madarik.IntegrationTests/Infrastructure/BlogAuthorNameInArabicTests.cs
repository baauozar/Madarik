using System.Globalization;
using Madarik.Application.Features.Courses.Commands.Admin;
using Madarik.Domain.Entities;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Repositories;
using Madarik.Infrastructure.Security;
using Madarik.WebUI.Formatting;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>The Arabic home page and journal printed the article author in Latin letters ("Dr. Tariq Al-Mansoor").</summary>
public sealed class BlogAuthorNameInArabicTests
{
    private static AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"BlogAuthor_{Guid.NewGuid():N}").Options);

    private static string InCulture(string culture, Func<string> read)
    {
        var (ui, cur) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = new CultureInfo(culture);
        try { return read(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, cur); }
    }

    [Fact]
    public async Task AnArticleWithAnArabicAuthorName_ShowsItOnArabicPagesOnly()
    {
        await using var db = NewDb();
        var category = new Category("Security", "الأمن", "security");
        db.Add(category);
        await db.SaveChangesAsync();
        await new CreateBlogPostCommandHandler(db, new HtmlSanitizerService()).Handle(new CreateBlogPostCommand(
            "Strict CSP", "سياسة صارمة", "Excerpt", "مقتطف", "<p>x</p>", "<p>س</p>", "/c.jpg", category.Id,
            "Dr. Tariq Al-Mansoor", "د. طارق المنصور"), default);

        var post = (await new BlogReadRepository(db).GetLatestPostsAsync(1)).Single();

        Assert.Equal("د. طارق المنصور", InCulture("ar", () => CultureFormatter.Pick(post.AuthorName, post.AuthorNameAr)));
        Assert.Equal("Dr. Tariq Al-Mansoor", InCulture("en", () => CultureFormatter.Pick(post.AuthorName, post.AuthorNameAr)));
    }

    [Fact]
    public async Task AnArticleWithoutAnArabicName_KeepsTheOneItHas()
    {
        await using var db = NewDb();
        var category = new Category("Security", "الأمن", "security");
        db.AddRange(category, new BlogPost("P", "م", "p", "E", "م", "<p>x</p>", "<p>س</p>", "/c.jpg", category.Id, "Author"));
        await db.SaveChangesAsync();

        var post = (await new BlogReadRepository(db).GetLatestPostsAsync(1)).Single();

        Assert.Equal("Author", InCulture("ar", () => CultureFormatter.Pick(post.AuthorName, post.AuthorNameAr)));
    }

    [Fact]
    public void ArabicAuthorName_HasTheColumnLimit()
    {
        var command = new CreateBlogPostCommand("T", "ع", "E", "م", "<p>x</p>", "<p>س</p>", "/c.jpg", Guid.NewGuid(), "A", new string('ا', 101));
        Assert.False(new CreateBlogPostCommandValidator().Validate(command).IsValid);
    }
}
