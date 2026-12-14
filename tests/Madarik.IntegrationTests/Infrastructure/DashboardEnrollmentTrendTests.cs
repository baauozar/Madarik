using Madarik.Application.Features.Dashboards.DTOs;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Repositories;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>The enrolment chart on both dashboards: 30 continuous days, grouped in the database, and an instructor sees only their own courses.</summary>
public sealed class DashboardEnrollmentTrendTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(TestClock.NowUtc);

    [Fact]
    public void EmptyDays_AreZero_AndTheSeriesEndsToday()
    {
        var series = EnrollmentTrend.Fill(Today, 5, new Dictionary<DateOnly, int> { [Today.AddDays(-1)] = 3 });

        Assert.Equal([0, 0, 0, 3, 0], series.Select(p => p.Count));
        Assert.Equal(Today.AddDays(-4), series[0].Day);
        Assert.Equal(Today, series[^1].Day);
    }

    [Fact]
    public async Task TheTrend_CountsEnrollmentsPerDay_InsideTheWindow_AndOnlyTheInstructorsOwnCourses()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            db.Users.AddRange(
                new ApplicationUser { Id = "mine", UserName = "a@test", Email = "a@test" },
                new ApplicationUser { Id = "other", UserName = "b@test", Email = "b@test" },
                new ApplicationUser { Id = "s1", UserName = "s1@test", Email = "s1@test" },
                new ApplicationUser { Id = "s2", UserName = "s2@test", Email = "s2@test" },
                new ApplicationUser { Id = "s3", UserName = "s3@test", Email = "s3@test" });
            var category = new Category("Engineering", "الهندسة", "engineering");
            var me = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", "/i.jpg", "mine");
            var them = new InstructorProfile("J", "ج", "T", "ل", "B", "ن", "B", "ن", "/j.jpg", "other");
            Course NewCourse(string slug, Guid instructorId) => new(slug, slug, slug, "Valid description here.", "وصف صالح هنا.",
                10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructorId, false, 0, 60, CourseStatus.Published);
            var myCourse = NewCourse("mine-course", me.Id);
            var theirCourse = NewCourse("their-course", them.Id);
            db.AddRange(category, me, them, myCourse, theirCourse);

            Enrollment At(string student, Course course, int daysAgo, int hour)
            {
                var e = new Enrollment(student, student, course.Id);
                e.StampCreated(Today.AddDays(-daysAgo).ToDateTime(new TimeOnly(hour, 0), DateTimeKind.Utc));
                return e;
            }

            db.AddRange(
                At("s1", myCourse, 0, 1), At("s2", myCourse, 0, 8),   // today: two
                At("s3", myCourse, 2, 23),                           // two days ago
                At("s1", theirCourse, 0, 5),                         // another instructor's course
                At("s2", theirCourse, 40, 5));                       // outside the window
            await db.SaveChangesAsync();
        }

        using var services = new ServiceCollection().AddHybridCache().Services.BuildServiceProvider();
        await using var context = database.NewContext();
        var repository = new DashboardReadRepository(context, services.GetRequiredService<HybridCache>(), TestClock.New());

        var admin = (await repository.GetAdminDashboardAsync()).EnrollmentTrend;
        Assert.Equal(EnrollmentTrend.Days, admin.Count);
        Assert.Equal(3, admin[^1].Count);
        Assert.Equal(1, admin[^3].Count);
        Assert.Equal(4, admin.Sum(p => p.Count));

        var instructor = (await repository.GetInstructorDashboardAsync("mine")).EnrollmentTrend;
        Assert.Equal(2, instructor[^1].Count);
        Assert.Equal(3, instructor.Sum(p => p.Count));
    }
}
