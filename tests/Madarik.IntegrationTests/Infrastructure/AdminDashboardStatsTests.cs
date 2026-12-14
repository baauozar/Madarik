using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Repositories;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>The admin dashboard counts come from the whole database, not from the list of latest courses shown.</summary>
public sealed class AdminDashboardStatsTests
{
    [Fact]
    public async Task Counts_CoverAllCourses_NotOnlyTheRecentList()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            db.Users.Add(new ApplicationUser { Id = "instructor-id", UserName = "i@academy.test", Email = "i@academy.test" });
            var category = new Category("Engineering", "الهندسة", "engineering");
            var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", "/i.jpg", "instructor-id");
            db.AddRange(category, instructor);
            for (var i = 0; i < 25; i++)
            {
                db.Add(new Course($"Course {i}", $"دورة {i}", $"course-{i}", "Valid description here.", "وصف صالح هنا.",
                    10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60,
                    i < 22 ? CourseStatus.PendingReview : CourseStatus.Published));
            }
            await db.SaveChangesAsync();
        }

        using var services = new ServiceCollection().AddHybridCache().Services.BuildServiceProvider();
        await using var context = database.NewContext();
        var dashboard = await new DashboardReadRepository(context, services.GetRequiredService<HybridCache>(), TestClock.New())
            .GetAdminDashboardAsync();

        Assert.Equal(25, dashboard.TotalCourses);
        Assert.Equal(22, dashboard.PendingReviewCourses);
        Assert.Equal(8, dashboard.RecentCourses.Count);
    }
}
