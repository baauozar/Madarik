using Madarik.Application.Features.Courses.Commands.CreateCourse;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// Made-up values used to fill gaps: a 4.9 rating for an instructor with no reviews, every admin-created course marked
/// popular, and an unrelated demo video played as the preview of a lesson that has none.
/// </summary>
public sealed class NoInventedDataTests
{
    [Fact]
    public void ANewInstructor_HasNoRating()
        => Assert.Equal(0m, new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", null, "user").AverageRating);

    [Fact]
    public void ACourse_IsNotPopular_UnlessTheAdminChoosesIt()
        => Assert.False(new CreateCourseCommand
        {
            TitleEn = "T",
            TitleAr = "ع",
            DescriptionEn = "D",
            DescriptionAr = "و",
            Price = 0m,
            PromoVideoEmbedUrl = "",
            CategoryId = Guid.NewGuid(),
        }.IsPopular);

    [Fact]
    public void ACourseLength_IsNeverTyped_NorInvented()
    {
        // The command had a default of 600 ("10 hours" on every admin-created course), then a typed number that could
        // disagree with the lessons. The length now comes only from the lessons, and a new course starts at 0.
        Assert.Null(typeof(CreateCourseCommand).GetProperty("TotalDurationMinutes"));
        Assert.Equal(0, new Course("T", "ع", "t", "Valid description here.", "وصف صالح هنا.", 0m, "/t.jpg",
            "https://player.vimeo.com/video/67957799", Guid.NewGuid(), Guid.NewGuid()).TotalDurationMinutes);
    }

    [Fact]
    public void ANewCourseEntity_IsNotPopular_ByDefault()
        => Assert.False(new Course("T", "ع", "t", "Valid description here.", "وصف صالح هنا.", 0m, "/t.jpg", "https://player.vimeo.com/video/67957799", Guid.NewGuid(), Guid.NewGuid()).IsPopular);

    [Fact]
    public void ANewArticle_HasNoMadeUpAuthor()
    {
        var parameter = typeof(BlogPost).GetConstructors().Single(c => c.GetParameters().Length > 5)
            .GetParameters().Single(p => p.Name == "authorName");
        Assert.False(parameter.HasDefaultValue);
    }

    [Fact]
    public async Task AFreePreviewLessonWithoutAVideo_HasNoPreview()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Preview_{Guid.NewGuid():N}").Options);
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", null, "inst");
        var course = new Course("Preview course", "دورة المعاينة", "preview", "Valid description here.", "وصف صالح هنا.",
            10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
        var section = new CourseSection(course.Id, "One", "واحد", 1);
        db.AddRange(category, instructor, course, section,
            new CourseLecture(section.Id, "No video yet", "بلا فيديو", "5:00", 1, isFreePreview: true));
        await db.SaveChangesAsync();
        var repository = new CourseReadRepository(db, new ServiceCollection().AddHybridCache().Services.BuildServiceProvider().GetRequiredService<HybridCache>());

        var lecture = (await repository.GetBySlugAsync("preview"))!.Sections.Single().Lectures.Single();

        Assert.Null(lecture.PreviewEmbedUrl);
        Assert.False(lecture.CanPreview);
    }
}
