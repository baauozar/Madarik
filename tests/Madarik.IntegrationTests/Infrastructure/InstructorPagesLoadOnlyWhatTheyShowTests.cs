using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Repositories;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// Every instructor page (dashboard, courses, analytics, announcements, curriculum) loaded every course with all its
/// sections and lessons to fill a course picker. The list now carries counts; the curriculum page loads one course.
/// </summary>
public sealed class InstructorPagesLoadOnlyWhatTheyShowTests
{
    private static async Task<(Guid First, Guid Second)> SeedAsync(SqliteTestDatabase database)
    {
        await using var db = database.NewContext();
        db.Users.AddRange(
            new ApplicationUser { Id = "owner", UserName = "o@test.local", Email = "o@test.local" },
            new ApplicationUser { Id = "other", UserName = "x@test.local", Email = "x@test.local" });
        var category = new Category("Engineering", "الهندسة", "engineering");
        var owner = new InstructorProfile("O", "م", "T", "ل", "B", "ن", "B", "ن", null, "owner");
        var first = new Course("First", "الأولى", "first", "Valid description here.", "وصف صالح هنا.",
            0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, owner.Id, false, 0, 60, CourseStatus.Published);
        var second = new Course("Second", "الثانية", "second", "Valid description here.", "وصف صالح هنا.",
            0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, owner.Id, false, 0, 60, CourseStatus.Draft);
        var s1 = new CourseSection(first.Id, "S1", "ق1", 1);
        var s2 = new CourseSection(first.Id, "S2", "ق2", 2);
        db.AddRange(category, owner, first, second, s1, s2,
            new CourseLecture(s1.Id, "L1", "د1", "05:00", 1), new CourseLecture(s1.Id, "L2", "د2", "05:00", 2),
            new CourseLecture(s2.Id, "L3", "د3", "05:00", 1));
        await db.SaveChangesAsync();
        return (first.Id, second.Id);
    }

    private static DashboardReadRepository Repository(Madarik.Infrastructure.Persistence.AppDbContext db, ServiceProvider services)
        => new(db, services.GetRequiredService<HybridCache>(), TestClock.New());

    [Fact]
    public async Task TheCourseList_HasCountsButNoCurriculum()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var (first, second) = await SeedAsync(database);
        using var services = new ServiceCollection().AddHybridCache().Services.BuildServiceProvider();
        await using var db = database.NewContext();

        var courses = (await Repository(db, services).GetInstructorDashboardAsync("owner")).MyCourses;

        Assert.All(courses, c => Assert.Empty(c.Sections));
        var withCurriculum = courses.Single(c => c.Id == first);
        Assert.Equal((2, 3), (withCurriculum.TotalSectionsCount, withCurriculum.TotalLecturesCount));
        Assert.Equal((0, 0), (courses.Single(c => c.Id == second).TotalSectionsCount, courses.Single(c => c.Id == second).TotalLecturesCount));
    }

    [Fact]
    public async Task OneCoursesCurriculum_IsLoadedForItsOwnerOnly()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var (first, _) = await SeedAsync(database);
        using var services = new ServiceCollection().AddHybridCache().Services.BuildServiceProvider();
        await using var db = database.NewContext();
        var repository = Repository(db, services);

        var course = await repository.GetInstructorCourseCurriculumAsync("owner", first);
        Assert.NotNull(course);
        Assert.Equal(["S1", "S2"], course.Sections.Select(s => s.TitleEn));
        Assert.Equal(3, course.TotalLecturesCount);

        Assert.Null(await repository.GetInstructorCourseCurriculumAsync("other", first));
    }

    [Fact]
    public async Task TheAdminInstructorPicker_HasEveryInstructor_WithoutTheirBios()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedAsync(database);
        using var services = new ServiceCollection().AddHybridCache().Services.BuildServiceProvider();
        await using var db = database.NewContext();

        var option = Assert.Single(await Repository(db, services).GetInstructorOptionsAsync());

        Assert.Equal(("O", "م", 2), (option.FullNameEn, option.FullNameAr, option.AvailableCoursesCount));
        Assert.All(new[] { option.TitleEn, option.BioSummaryEn, option.BioSummaryAr, option.BioFullEn, option.BioFullAr }, Assert.Empty);
    }
}
