using Madarik.Application.Common.Exceptions;
using Madarik.Application.Features.Courses.Queries.GetCourseForReview;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// The admin's course review page shows a course whatever its status, so nobody else may read it: the course's own
/// instructor and a student get "not found", exactly like a course that does not exist, and so does a deleted course.
/// </summary>
public sealed class CourseReviewPageIsAdminOnlyTests
{
    private static AppDbContext NewDb()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"ReviewAccess_{Guid.NewGuid():N}").Options);

    private static async Task<Course> SeedDraftAsync(AppDbContext db)
    {
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", null, "owner");
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Draft);
        db.AddRange(category, instructor, course);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return course;
    }

    [Theory]
    [InlineData("instructor")]
    [InlineData("student")]
    public async Task ANonAdmin_GetsNotFound_EvenForTheirOwnCourse(string who)
    {
        await using var db = NewDb();
        var course = await SeedDraftAsync(db);
        var user = who == "instructor" ? TestUser.Instructor("owner") : TestUser.Student("student");

        await Assert.ThrowsAsync<NotFoundException>(() =>
            new GetCourseForReviewQueryHandler(db, user).Handle(new GetCourseForReviewQuery(course.Id), default).AsTask());
    }

    [Fact]
    public async Task ADeletedCourse_IsNotFound_EvenForAnAdmin()
    {
        await using var db = NewDb();
        var course = await SeedDraftAsync(db);
        var tracked = await db.Courses.SingleAsync(c => c.Id == course.Id);
        tracked.MarkDeleted();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        await Assert.ThrowsAsync<NotFoundException>(() =>
            new GetCourseForReviewQueryHandler(db, TestUser.Admin()).Handle(new GetCourseForReviewQuery(course.Id), default).AsTask());
    }
}
