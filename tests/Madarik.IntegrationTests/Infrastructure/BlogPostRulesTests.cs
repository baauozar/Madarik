using Madarik.Application.Features.Courses.Commands.Admin;
using Madarik.Domain.Entities;
using Madarik.Domain.Exceptions;
using Madarik.Infrastructure.Security;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>Editing a post follows the same rules as creating it, and a duplicate slug is rejected with a message, not a 500 error.</summary>
public sealed class BlogPostRulesTests
{
    private static UpdateBlogPostCommand Update(string cover, string title = "Title")
        => new(Guid.NewGuid(), title, "عنوان", "Excerpt", "مقتطف", "<p>x</p>", "<p>س</p>", cover, Guid.NewGuid(), "", "", RowVersion: null);

    [Theory]
    [InlineData("https://evil.example/cover.jpg")]
    [InlineData("//evil.example/cover.jpg")]
    public void Update_RefusesACoverOutsideTheSite(string cover)
        => Assert.False(new UpdateBlogPostCommandValidator().Validate(Update(cover)).IsValid);

    [Fact]
    public void Update_WithBlankCoverAndAuthor_KeepsThemAndIsValid()
        => Assert.True(new UpdateBlogPostCommandValidator().Validate(Update("")).IsValid);

    [Fact]
    public void Update_RefusesATitleLongerThanTheColumn()
        => Assert.False(new UpdateBlogPostCommandValidator().Validate(Update("", new string('a', 201))).IsValid);

    [Fact]
    public async Task Create_WithATitleWhoseLinkIsTaken_IsARuleError()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var category = new Category("Engineering", "الهندسة", "engineering");
        await using (var db = database.NewContext())
        {
            db.AddRange(category, new BlogPost("Clean Code", "كود", "clean-code", "E", "م", "<p>x</p>", "<p>س</p>", "/c.jpg", category.Id, "Author"));
            await db.SaveChangesAsync();
        }

        await using var context = database.NewContext();
        await Assert.ThrowsAsync<BusinessRuleException>(() => new CreateBlogPostCommandHandler(context, new HtmlSanitizerService())
            .Handle(new CreateBlogPostCommand("Clean  Code", "كود نظيف", "E", "م", "<p>x</p>", "<p>س</p>", "/c.jpg", category.Id, "Author"), default).AsTask());
    }
}
