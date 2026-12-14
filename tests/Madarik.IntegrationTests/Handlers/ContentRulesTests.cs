using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Validators;
using Madarik.Application.Features.Blog.Commands.CreateBlogComment;
using Madarik.Domain.Entities;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

public sealed class ContentRulesTests
{
    [Theory]
    [InlineData("sara@example.com", true)]
    [InlineData("first.last+tag@sub.example.co", true)]
    [InlineData("a?cc=attacker%40evil.com&body=hi&x=@evil.com", false)] // became extra mailto: parameters
    [InlineData("a b@example.com", false)]
    [InlineData("x@localhost", false)]
    [InlineData("<script>@example.com", false)]
    public void StrictEmail(string value, bool ok) => Assert.Equal(ok, ContentRules.IsStrictEmail(value));

    [Theory]
    [InlineData("/img/courses/course-architecture.svg", true)]
    [InlineData("/uploads/courses/abc.webp", true)]
    [InlineData("https://tracker.example/pixel.png", false)] // would track every visitor
    [InlineData("//tracker.example/pixel.png", false)]
    [InlineData("/\\tracker.example/pixel.png", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("", false)]
    public void SiteRelativeImage(string value, bool ok) => Assert.Equal(ok, ContentRules.IsSiteRelativeImage(value));

    [Theory]
    [InlineData("https://tracker.example/pixel.png", false)] // the admin form used to allow any https link
    [InlineData("//tracker.example/pixel.png", false)]
    [InlineData("/\\tracker.example/pixel.png", false)]
    [InlineData("/uploads/instructors/photo.webp", true)]
    [InlineData("", true)]   // keeps the current photo
    [InlineData(null, true)]
    public void InstructorPhoto_OnAdminUpdate_MustBeAPathOnThisSite(string? photoUrl, bool ok)
    {
        var command = new Madarik.Application.Features.Instructors.Commands.UpdateInstructor.UpdateInstructorCommand(
            Guid.NewGuid(), "Sara", "سارة", "Engineer", "مهندسة", "A summary long enough.", "ملخص طويل بما يكفي هنا.", "", "",
            photoUrl, RowVersion: null);
        var form = new Madarik.WebUI.Areas.Admin.Models.AdminCreateInstructorViewModel
        {
            FullNameEn = "Sara",
            FullNameAr = "سارة",
            TitleEn = "Engineer",
            TitleAr = "مهندسة",
            BioSummaryEn = "A summary long enough.",
            BioSummaryAr = "ملخص طويل بما يكفي هنا.",
            PhotoUrl = photoUrl
        };

        Assert.Equal(ok, new Madarik.Application.Features.Instructors.Commands.UpdateInstructor.UpdateInstructorCommandValidator().Validate(command).IsValid);
        Assert.Equal(ok, System.ComponentModel.DataAnnotations.Validator.TryValidateObject(
            form, new System.ComponentModel.DataAnnotations.ValidationContext(form), null, validateAllProperties: true));
    }

    [Theory]
    [InlineData("https://tracker.example/pixel.png")]
    [InlineData("//tracker.example/pixel.png")]
    [InlineData("/\\tracker.example/pixel.png")]
    [InlineData("javascript:alert(1)")]
    public void CreateCourse_RejectsACoverUrlOutsideTheAllowedForms(string coverUrl)
    {
        var validator = new Madarik.Application.Features.Courses.Commands.CreateCourse.CreateCourseCommandValidator();

        var rejected = validator.Validate(NewCourse(coverUrl));
        var accepted = validator.Validate(NewCourse("/uploads/courses/abc.webp"));

        Assert.Contains(rejected.Errors, e => e.PropertyName == nameof(Madarik.Application.Features.Courses.Commands.CreateCourse.CreateCourseCommand.FallbackThumbnailUrl));
        Assert.True(accepted.IsValid, string.Join("; ", accepted.Errors));
    }

    private static Madarik.Application.Features.Courses.Commands.CreateCourse.CreateCourseCommand NewCourse(string coverUrl) => new()
    {
        TitleEn = "Clean Architecture",
        TitleAr = "المعمارية النظيفة",
        DescriptionEn = "A long enough English description.",
        DescriptionAr = "وصف عربي طويل بما يكفي للتحقق.",
        Price = 10m,
        PromoVideoEmbedUrl = "https://player.vimeo.com/video/67957799",
        CategoryId = Guid.NewGuid(),
        FallbackThumbnailUrl = coverUrl
    };

    private static AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Blog_{Guid.NewGuid():N}").Options);

    [Fact]
    public async Task Comment_OnMissingPost_IsNotFound()
    {
        var db = NewDb();
        await Assert.ThrowsAsync<NotFoundException>(() => new CreateBlogCommentCommandHandler(db, UnlimitedThrottle.Instance, TestRepeatKeys.Instance)
            .Handle(new CreateBlogCommentCommand(Guid.NewGuid(), "Sara", "sara@example.com", "Hello", null), default).AsTask());
    }

    [Fact]
    public async Task Reply_ToACommentOfAnotherPost_IsNotFound()
    {
        var db = NewDb();
        var category = new Category("Engineering", "الهندسة", "engineering");
        db.Categories.Add(category);
        var postA = new BlogPost("A", "أ", "post-a", "Excerpt", "مقتطف", "<p>a</p>", "<p>أ</p>", "/img/a.svg", category.Id, "Author");
        var postB = new BlogPost("B", "ب", "post-b", "Excerpt", "مقتطف", "<p>b</p>", "<p>ب</p>", "/img/b.svg", category.Id, "Author");
        db.BlogPosts.AddRange(postA, postB);
        var commentOnA = new BlogComment(postA.Id, "Ali", "ali@example.com", "First", null, isApproved: true);
        db.BlogComments.Add(commentOnA);
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => new CreateBlogCommentCommandHandler(db, UnlimitedThrottle.Instance, TestRepeatKeys.Instance)
            .Handle(new CreateBlogCommentCommand(postB.Id, "Sara", "sara@example.com", "Reply", commentOnA.Id), default).AsTask());

        var ok = await new CreateBlogCommentCommandHandler(db, UnlimitedThrottle.Instance, TestRepeatKeys.Instance)
            .Handle(new CreateBlogCommentCommand(postA.Id, "Sara", "sara@example.com", "Reply", commentOnA.Id), default);
        Assert.NotEqual(Guid.Empty, ok);
    }
}
