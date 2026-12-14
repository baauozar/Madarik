using Madarik.Application.Features.Courses.Commands.CreateReview;
using Madarik.Application.Features.Instructors.Commands.UpdateInstructor;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// Counters (students, reviews, instructor average) are changed by someone other than the form's owner: they must not cause
/// an open edit page to be rejected as "someone else edited it". Editing the content itself is still rejected. SQLite, so the interceptor and ExecuteUpdate work.
/// </summary>
public sealed class CounterUpdatesKeepEditFormsValidTests
{
    private static async Task<(Guid CourseId, Guid InstructorId)> SeedAsync(AppDbContext db)
    {
        foreach (var id in new[] { "instructor-id", "student-a" })
            db.Users.Add(new ApplicationUser { Id = id, UserName = $"{id}@academy.test", Email = $"{id}@academy.test" });

        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", "/i.jpg", "instructor-id");
        db.AddRange(category, instructor);
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            100m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
        db.Add(course);
        db.Add(new Enrollment("student-a", course.Id));
        await db.SaveChangesAsync();
        return (course.Id, instructor.Id);
    }

    private static UpdateInstructorCommand Rename(Guid id, string name, byte[] version)
        => new(id, name, "س", "T", "ل", "B", "ن", "B", "ن", "/i.jpg", version);

    [Fact]
    public async Task NewStudentsAndReviews_DoNotChangeTheEditVersion()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid courseId, instructorId;
        await using (var db = database.NewContext()) (courseId, instructorId) = await SeedAsync(db);

        Guid courseVersion, instructorVersion;
        await using (var db = database.NewContext())
        {
            courseVersion = (await db.Courses.SingleAsync()).EditVersion;
            instructorVersion = (await db.InstructorProfiles.SingleAsync()).EditVersion;
            Assert.NotEqual(Guid.Empty, courseVersion);
        }

        await using (var db = database.NewContext())
        {
            await db.Courses.ExecuteUpdateAsync(s => s.SetProperty(c => c.EnrolledStudentsCount, c => c.EnrolledStudentsCount + 1));
            // The admin features the course from the list: the instructor's open edit form stays valid.
            (await db.Courses.SingleAsync()).SetPopular(true);
            await db.SaveChangesAsync();
            // ReviewsCount on the course and AverageRating on the instructor, saved through the change tracker.
            await new CreateCourseReviewCommandHandler(db, TestUser.Student("student-a")).Handle(new CreateCourseReviewCommand(courseId, "student-a", "S", 4, "Good course"), default);
        }

        await using (var db = database.NewContext())
        {
            Assert.Equal(1, (await db.Courses.SingleAsync()).ReviewsCount);
            Assert.Equal(courseVersion, (await db.Courses.SingleAsync()).EditVersion);
            Assert.Equal(instructorVersion, (await db.InstructorProfiles.SingleAsync()).EditVersion);

            Assert.True(await new UpdateInstructorCommandHandler(db).Handle(Rename(instructorId, "Renamed", instructorVersion.ToByteArray()), default));
        }
    }

    [Fact]
    public async Task ContentEditBySomeoneElse_StillRejectsTheStaleForm()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid instructorId;
        await using (var db = database.NewContext()) (_, instructorId) = await SeedAsync(db);

        byte[] opened;
        await using (var db = database.NewContext())
            opened = (await db.InstructorProfiles.SingleAsync()).EditVersion.ToByteArray();

        await using (var db = database.NewContext())
            Assert.True(await new UpdateInstructorCommandHandler(db).Handle(Rename(instructorId, "First", opened), default));

        await using (var db = database.NewContext())
        {
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(async () =>
                await new UpdateInstructorCommandHandler(db).Handle(Rename(instructorId, "Second", opened), default));
            Assert.Equal("First", (await db.InstructorProfiles.SingleAsync()).FullNameEn);
        }
    }

    [Fact]
    public async Task ReviewingAgain_RewritesTheSameRow_AndTheIndexRejectsASecondOne()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid courseId;
        await using (var db = database.NewContext()) (courseId, _) = await SeedAsync(db);

        Guid first, second;
        await using (var db = database.NewContext())
            first = await new CreateCourseReviewCommandHandler(db, TestUser.Student("student-a")).Handle(new CreateCourseReviewCommand(courseId, "student-a", "S", 2, "Not great"), default);
        await using (var db = database.NewContext())
            second = await new CreateCourseReviewCommandHandler(db, TestUser.Student("student-a")).Handle(new CreateCourseReviewCommand(courseId, "student-a", "S", 5, "Better now"), default);

        await using (var db = database.NewContext())
        {
            Assert.Equal(first, second);
            var review = await db.CourseReviews.IgnoreQueryFilters().SingleAsync();
            Assert.Equal(5, review.Rating);

            // The race the index closes: a second live row for the same student.
            db.CourseReviews.Add(new CourseReview(courseId, "S", "/a.svg", "Duplicate", 1, "student-a"));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
    }
}
