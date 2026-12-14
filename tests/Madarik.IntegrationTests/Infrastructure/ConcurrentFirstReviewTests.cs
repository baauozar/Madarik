using Madarik.Application.Features.Courses.Commands.CreateReview;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// One review per student (unique index): if a competing request saves its review first, the second request rewrites the same row instead of failing with a 500 error.
/// </summary>
public sealed class ConcurrentFirstReviewTests
{
    /// <summary>Before the first save, adds a review for the same student from another context, as if a concurrent request got there first.</summary>
    private sealed class CompetingReviewFirst(SqliteTestDatabase database, Guid courseId) : SaveChangesInterceptor
    {
        private bool _done;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!_done && eventData.Context!.ChangeTracker.Entries<CourseReview>().Any(e => e.State == EntityState.Added))
            {
                _done = true;
                await using var other = database.NewContext();
                other.CourseReviews.Add(new CourseReview(courseId, "Student", "", "First tab", 2, "student"));
                await other.SaveChangesAsync(cancellationToken);
            }

            return result;
        }
    }

    [Fact]
    public async Task SecondTab_RewritesTheReviewTheFirstTabSaved()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid courseId;
        await using (var db = database.NewContext())
        {
            foreach (var id in new[] { "instructor-id", "student" })
                db.Users.Add(new ApplicationUser { Id = id, UserName = $"{id}@academy.test", Email = $"{id}@academy.test" });
            var category = new Category("Engineering", "الهندسة", "engineering");
            var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", "/i.jpg", "instructor-id");
            var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
                10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
            db.AddRange(category, instructor, course, new Enrollment("student", course.Id));
            await db.SaveChangesAsync();
            courseId = course.Id;
        }

        await using (var db = database.NewContext(new CompetingReviewFirst(database, courseId)))
            await new CreateCourseReviewCommandHandler(db, TestUser.Student("student")).Handle(
                new CreateCourseReviewCommand(courseId, "student", "Student", 5, "Second tab, the one that counts"), default);

        await using (var db = database.NewContext())
        {
            var review = await db.CourseReviews.SingleAsync();
            Assert.Equal(5, review.Rating);
            Assert.Equal("Second tab, the one that counts", review.Comment);
        }
    }
}
