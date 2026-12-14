using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Repositories;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>The public instructor pages count published courses only; a draft is not a "published course".</summary>
public sealed class PublicInstructorCountsTests
{
    [Fact]
    public async Task InstructorCard_CountsPublishedCoursesOnly()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid instructorId;
        await using (var db = database.NewContext())
        {
            db.Users.Add(new ApplicationUser { Id = "instructor-id", UserName = "i@academy.test", Email = "i@academy.test" });
            var category = new Category("Engineering", "الهندسة", "engineering");
            var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", null, "instructor-id");
            db.AddRange(category, instructor);
            foreach (var (slug, status) in new[] { ("a", CourseStatus.Published), ("b", CourseStatus.Draft), ("c", CourseStatus.PendingReview) })
                db.Add(new Course($"Course {slug}", $"دورة {slug}", slug, "Valid description here.", "وصف صالح هنا.",
                    10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, status));
            await db.SaveChangesAsync();
            instructorId = instructor.Id;
        }

        await using var context = database.NewContext();
        var repository = new InstructorReadRepository(context);
        Assert.Equal(1, (await repository.GetByIdAsync(instructorId))!.AvailableCoursesCount);
        Assert.Equal(1, Assert.Single(await repository.GetAllInstructorsAsync()).AvailableCoursesCount);
    }
}
