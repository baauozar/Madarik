using Madarik.Application.Common.Options;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Classroom.Queries;
using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.Infrastructure;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// Video links were normalised only by the callers (an entity could store any string, and the classroom fell back to the
/// raw stored link), the Vimeo privacy hash was dropped (unlisted videos would not play), and the attachment link signer
/// had no direct test.
/// </summary>
public sealed class VideoAndAttachmentLinksTests
{
    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ")]
    [InlineData("https://m.youtube.com/watch?v=dQw4w9WgXcQ&t=5", "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ")]
    [InlineData("https://youtube.com/live/dQw4w9WgXcQ", "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ")]
    [InlineData("https://vimeo.com/76979871", "https://player.vimeo.com/video/76979871")]
    [InlineData("https://player.vimeo.com/video/76979871?h=a1b2c3d4e5", "https://player.vimeo.com/video/76979871?h=a1b2c3d4e5")]
    [InlineData("https://vimeo.com/76979871/a1b2c3d4e5", "https://player.vimeo.com/video/76979871?h=a1b2c3d4e5")]
    [InlineData("https://vimeo.com/channels/staffpicks/76979871", "https://player.vimeo.com/video/76979871")]
    public void AllowedLinks_BecomeTheSafeEmbed(string pasted, string embed)
    {
        Assert.True(VideoEmbedAllowlist.TryNormalize(pasted, out var normalised));
        Assert.Equal(embed, normalised);
    }

    [Theory]
    [InlineData("http://www.youtube.com/watch?v=dQw4w9WgXcQ")]          // not https
    [InlineData("javascript:alert(1)")]
    [InlineData("https://evil.example/embed/dQw4w9WgXcQ")]
    [InlineData("https://player.vimeo.com/video/76979871?h=<script>")]   // a hash that is not a hash
    [InlineData("https://vimeo.com/76979871/not-a-hash!")]
    public void OtherLinks_AreRefused(string pasted)
        => Assert.False(VideoEmbedAllowlist.TryNormalize(pasted, out _));

    [Fact]
    public void ALessonVideo_IsNormalisedInTheEntity_AndABadOneIsARuleError()
    {
        var lecture = new CourseLecture(Guid.NewGuid(), "Lesson", "درس", "05:00", 1);

        lecture.UpdateVideoUrl("https://youtu.be/dQw4w9WgXcQ");
        Assert.Equal("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ", lecture.VideoEmbedUrl);

        Assert.Throws<BusinessRuleException>(() => lecture.UpdateVideoUrl("https://evil.example/v.mp4"));
        Assert.Equal("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ", lecture.VideoEmbedUrl);

        lecture.UpdateVideoUrl("  ");
        Assert.Null(lecture.VideoEmbedUrl);
    }

    [Fact]
    public void ACoursePromo_IsNormalisedInTheEntity_AndABadOneIsARuleError()
    {
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            10m, "/t.jpg", "https://vimeo.com/76979871", Guid.NewGuid(), Guid.NewGuid());
        Assert.Equal("https://player.vimeo.com/video/76979871", course.PromoVideoEmbedUrl);

        Assert.Throws<BusinessRuleException>(() => new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            10m, "/t.jpg", "https://evil.example/promo.mp4", Guid.NewGuid(), Guid.NewGuid()));
    }

    // ───── signed attachment links ─────

    private static IConfiguration Key(string key) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Security:AttachmentSigningKey"] = key }).Build();

    private static readonly IConfiguration Signing = Key(new string('k', 40));
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

    private static (long Exp, string Sig) Parts(string url)
    {
        var query = new Uri("https://x.test" + url).Query.TrimStart('?').Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => p[1]);
        return (long.Parse(query["exp"], System.Globalization.CultureInfo.InvariantCulture), query["sig"]);
    }

    [Fact]
    public void ASignedLink_Verifies_ForItsAttachmentUserAndTime()
    {
        var attachment = Guid.NewGuid();
        var (exp, sig) = Parts(SignedResourceUrlHelper.GenerateSignedAttachmentUrl(attachment, "student-a", Signing, Now));

        Assert.True(SignedResourceUrlHelper.ValidateSignedUrl(attachment, "student-a", exp, sig, Signing, Now.AddMinutes(9)));
    }

    [Fact]
    public void ATamperedExpiredOrForeignLink_Fails()
    {
        var attachment = Guid.NewGuid();
        var (exp, sig) = Parts(SignedResourceUrlHelper.GenerateSignedAttachmentUrl(attachment, "student-a", Signing, Now));

        Assert.False(SignedResourceUrlHelper.ValidateSignedUrl(Guid.NewGuid(), "student-a", exp, sig, Signing, Now));      // other attachment
        Assert.False(SignedResourceUrlHelper.ValidateSignedUrl(attachment, "student-b", exp, sig, Signing, Now));          // other user
        Assert.False(SignedResourceUrlHelper.ValidateSignedUrl(attachment, "student-a", exp + 3600, sig, Signing, Now));   // stretched expiry
        Assert.False(SignedResourceUrlHelper.ValidateSignedUrl(attachment, "student-a", exp, sig, Signing, Now.AddMinutes(11)));   // expired
        Assert.False(SignedResourceUrlHelper.ValidateSignedUrl(attachment, "student-a", exp, sig, Key(new string('z', 40)), Now)); // other key
        Assert.False(SignedResourceUrlHelper.ValidateSignedUrl(attachment, "student-a", exp, "", Signing, Now));
    }

    [Fact]
    public void WithoutAKey_NoLinkIsSigned()
    {
        Assert.False(SignedResourceUrlHelper.HasValidSigningKey(Key("short")));
        Assert.Throws<InvalidOperationException>(() => SignedResourceUrlHelper.GenerateSignedAttachmentUrl(Guid.NewGuid(), "u", Key("short"), Now));
    }

    [Fact]
    public async Task TheClassroom_NeverPlaysAStoredLinkTheAllowlistRefuses()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid courseId;
        await using (var db = database.NewContext())
        {
            db.Users.AddRange(
                new ApplicationUser { Id = "student", UserName = "s@test.local", Email = "s@test.local" },
                new ApplicationUser { Id = "instructor", UserName = "i@test.local", Email = "i@test.local" });
            var category = new Category("Engineering", "الهندسة", "engineering");
            var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", null, "instructor");
            var course = new Course("Course", "دورة", "old-course", "Valid description here.", "وصف صالح هنا.",
                0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
            var section = new CourseSection(course.Id, "S", "ق", 1);
            db.AddRange(category, instructor, course, section, new CourseLecture(section.Id, "L", "د", "05:00", 1),
                new Enrollment("student", course.Id, "Student", "طالب"));
            await db.SaveChangesAsync();
            courseId = course.Id;
        }

        // A row written before the entity checked its links: an outside host, and the lesson has no video of its own.
        await using (var db = database.NewContext())
            await db.Database.ExecuteSqlAsync($"UPDATE [Courses] SET [PromoVideoEmbedUrl] = 'https://evil.example/promo.mp4' WHERE [Id] = {courseId}");

        await using var context = database.NewContext();
        var student = TestUser.Student("student");
        var view = await new GetClassroomQueryHandler(context, new ClassroomAccessService(context, student),
                Options.Create(new ClassroomOptions()), TestClock.New())
            .Handle(new GetClassroomQuery("student", "old-course"), default);

        Assert.Equal(string.Empty, view.PromoVideoEmbedUrl);
    }
}
