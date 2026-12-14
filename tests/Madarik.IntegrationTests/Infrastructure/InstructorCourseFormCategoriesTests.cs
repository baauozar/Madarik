using Madarik.Domain.Entities;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Repositories;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// The instructor course form takes its Category list from the instructor dashboard read. Categories are shared, so an
/// account without an instructor profile (an admin who also has the Instructor role) must still get every category.
/// </summary>
public sealed class InstructorCourseFormCategoriesTests
{
    [Fact]
    public async Task AnAccountWithoutAnInstructorProfile_StillGetsEveryCategory_ButNoCourses()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            db.Users.AddRange(
                new ApplicationUser { Id = "admin", UserName = "admin@test", Email = "admin@test" },
                new ApplicationUser { Id = "teacher", UserName = "t@test", Email = "t@test" });
            db.AddRange(
                new Category("Security", "الأمن", "security"),
                new Category("Architecture", "المعمارية", "architecture"),
                new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", "/i.jpg", "teacher"));
            await db.SaveChangesAsync();
        }

        using var services = new ServiceCollection().AddHybridCache().Services.BuildServiceProvider();
        await using var context = database.NewContext();
        var repository = new DashboardReadRepository(context, services.GetRequiredService<HybridCache>(), TestClock.New());

        var withoutProfile = await repository.GetInstructorDashboardAsync("admin");
        var withProfile = await repository.GetInstructorDashboardAsync("teacher");

        Assert.Equal(["Architecture", "Security"], withoutProfile.AvailableCategories.Select(c => c.NameEn));
        Assert.Empty(withoutProfile.MyCourses);
        Assert.Equal(["Architecture", "Security"], withProfile.AvailableCategories.Select(c => c.NameEn));
    }
}
