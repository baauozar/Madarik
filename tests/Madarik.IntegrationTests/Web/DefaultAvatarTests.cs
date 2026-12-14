using Madarik.Application.Features.Blog.Commands.CreateBlogComment;
using Madarik.Application.Features.Courses.Commands.CreateReview;
using Madarik.Application.Features.Instructors.Profile;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.TagHelpers;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// "No photo" is stored as null and drawn by AvatarTagHelper as the initial letter. The old default path was copied
/// into entities, handlers, the seeder, read repositories and an admin controller, and the file it pointed at is gone.
/// </summary>
public sealed class DefaultAvatarTests
{
    private const string OldDefaultFileName = "default-avatar";

    [Fact]
    public void DefaultAvatarPath_AppearsOnlyInTheAvatarTagHelper()
    {
        string[] skipped = ["bin", "obj", "node_modules", "wwwroot", "Migrations"];   // migrations must name the old value to clear it
        var offenders = Directory.EnumerateFiles(RepoPaths.Src(), "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".cshtml", StringComparison.Ordinal) ||
                        f.EndsWith(".js", StringComparison.Ordinal) || f.EndsWith(".json", StringComparison.Ordinal))
            .Where(f => !Path.GetRelativePath(RepoPaths.Root, f).Split(Path.DirectorySeparatorChar).Any(skipped.Contains))
            .Where(f => File.ReadAllText(f).Contains(OldDefaultFileName, StringComparison.OrdinalIgnoreCase))
            .Select(f => Path.GetRelativePath(RepoPaths.Root, f))
            .ToList();

        Assert.Equal([Path.Combine("src", "Madarik.WebUI", "TagHelpers", "AvatarTagHelper.cs")], offenders);
    }

    private static TestUser SignedIn(string id) => new(id, AppRoles.Instructor) { DisplayName = "I" };

    [Fact]
    public async Task NewProfileReviewAndComment_StoreNoAvatar()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"Avatar_{Guid.NewGuid():N}").Options);
        var category = new Category("Eng", "هندسة", "eng");
        var owner = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", photoUrl: null, "owner");
        var course = new Course("Course", "دورة", "course", "Valid description.", "وصف صالح للدورة.",
            0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, owner.Id, false, 0, 60, CourseStatus.Published);
        var post = new BlogPost("Post", "مقال", "post", "Excerpt", "مقتطف", "<p>x</p>", "<p>س</p>", "/c.jpg", category.Id, "Author");
        db.AddRange(category, owner, course, post, new Enrollment("student", course.Id));
        await db.SaveChangesAsync();

        await new SaveMyInstructorProfileCommandHandler(db, SignedIn("new-instructor"), TestClock.New()).Handle(new SaveMyInstructorProfileCommand(
            "New", "جديد", "Title", "لقب", "A summary long enough.", "ملخص طويل بما يكفي هنا.", "", "", RowVersion: null, RequestRowVersion: null), default);
        await new CreateCourseReviewCommandHandler(db, TestUser.Student("student")).Handle(new CreateCourseReviewCommand(course.Id, "student", "S", 5, "Good course"), default);
        await new CreateBlogCommentCommandHandler(db, UnlimitedThrottle.Instance, TestRepeatKeys.Instance).Handle(new CreateBlogCommentCommand(post.Id, "Reader", "reader@example.com", "Nice", null), default);

        Assert.Null((await db.InstructorProfiles.AsNoTracking().SingleAsync(p => p.ApplicationUserId == "new-instructor")).PhotoUrl);
        Assert.Null((await db.CourseReviews.AsNoTracking().SingleAsync()).ReviewerAvatarUrl);
        Assert.Null((await db.BlogComments.AsNoTracking().SingleAsync()).AvatarUrl);
        Assert.Null((await db.BlogPosts.AsNoTracking().SingleAsync()).AuthorAvatarUrl);
        Assert.Null(new Testimonial("S", "ط", "Quote", "اقتباس", avatarUrl: "  ").AvatarUrl);
    }

    private static async Task<TagHelperOutput> RenderAsync(string? src)
    {
        var helper = new AvatarTagHelper { Src = src, Name = "سارة", Class = "person__photo", Width = "72", Height = "72" };
        var context = new TagHelperContext([], new Dictionary<object, object>(), "id");
        var output = new TagHelperOutput("avatar", [], (_, _) => Task.FromResult<TagHelperContent>(new DefaultTagHelperContent()));
        await helper.ProcessAsync(context, output);
        return output;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/img/avatars/" + OldDefaultFileName + ".svg")]   // a row from before migration NullableAvatarUrls
    public async Task MissingAvatar_RendersTheDefault(string? src)
    {
        var output = await RenderAsync(src);

        Assert.Equal("span", output.TagName);
        Assert.Equal("person__photo avatar-initial", output.Attributes["class"].Value);
        Assert.Equal("س", output.Content.GetContent(System.Text.Encodings.Web.HtmlEncoder.Create(System.Text.Unicode.UnicodeRanges.All)));
        Assert.False(output.Attributes.ContainsName("src"));
    }

    [Theory]
    [InlineData("InstructorProfiles", "PhotoUrl", "/img/avatars/" + OldDefaultFileName + ".svg")]
    [InlineData("BlogComments", "AvatarUrl", "/img/avatars/" + OldDefaultFileName + ".svg")]
    [InlineData("BlogPosts", "AuthorAvatarUrl", "/img/avatars/" + OldDefaultFileName + ".svg")]
    [InlineData("CourseReviews", "ReviewerAvatarUrl", "")]
    [InlineData("Testimonials", "AvatarUrl", "")]
    public void RollingBackNullableAvatars_RestoresWhatEachTableStoredForNoPhoto(string table, string column, string noPhotoBefore)
    {
        var restore = new Madarik.Infrastructure.Migrations.NullableAvatarUrls().DownOperations
            .OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>()
            .Single(o => o.Sql.StartsWith($"UPDATE [{table}] SET [{column}]", StringComparison.Ordinal));

        Assert.Equal($"UPDATE [{table}] SET [{column}] = N'{noPhotoBefore}' WHERE [{column}] IS NULL;", restore.Sql);
    }

    [Fact]
    public async Task RealPhoto_RendersAnImage()
    {
        var output = await RenderAsync("/uploads/photo.webp");

        Assert.Equal("img", output.TagName);
        Assert.Equal("/uploads/photo.webp", output.Attributes["src"].Value);
    }
}
