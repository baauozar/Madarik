using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// The OneInstructorProfilePerAccount migration set a second profile aside but left its courses on it, so they disappeared
/// from the instructor's area and the catalogue. The follow-up migration (its own operations, run here on the SQLite schema;
/// the same repair SQL it runs on SQL Server) moves them to the kept profile, recomputes its rating and stamps the deletion.
/// </summary>
public sealed class SetAsideProfileRepairTests
{
    private const string Video = "https://player.vimeo.com/video/67957799";

    [Fact]
    public async Task TheRepair_MovesTheCoursesToTheKeptProfile_RecomputesTheRating_AndStampsTheDeletion()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid kept, setAside, otherAccountsDeleted, movedCourse, keptCourse;
        await using (var db = database.NewContext())
        {
            db.Users.AddRange(
                new ApplicationUser { Id = "sara", UserName = "s@academy.test", Email = "s@academy.test" },
                new ApplicationUser { Id = "omar", UserName = "o@academy.test", Email = "o@academy.test" },
                new ApplicationUser { Id = "placeholder", UserName = "p@academy.test", Email = "p@academy.test" });
            var category = new Category("Engineering", "الهندسة", "engineering");
            var keptProfile = new InstructorProfile("Sara", "سارة", "T", "ل", "B", "ن", "B", "ن", null, "sara");
            // Saved on another account first: the unique index (live profiles) refuses two at once, as in production.
            var setAsideProfile = new InstructorProfile("Sara", "سارة", "T", "ل", "B", "ن", "B", "ن", null, "placeholder");
            var omarDeleted = new InstructorProfile("Omar", "عمر", "T", "ل", "B", "ن", "B", "ن", null, "omar");
            var onKept = new Course("Kept course", "دورة باقية", "kept-course", "Valid description here.", "وصف صالح هنا.",
                10m, "/t.jpg", Video, category.Id, keptProfile.Id, false, 0, 60, CourseStatus.Published);
            var onSetAside = new Course("Hidden course", "دورة مخفية", "hidden-course", "Valid description here.", "وصف صالح هنا.",
                10m, "/t.jpg", Video, category.Id, setAsideProfile.Id, false, 0, 60, CourseStatus.Published);
            db.AddRange(category, keptProfile, setAsideProfile, omarDeleted, onKept, onSetAside,
                new CourseReview(onKept.Id, "A", null, "Good course", 5, "student-a"),
                new CourseReview(onSetAside.Id, "B", null, "Fair course", 2, "student-b"));
            await db.SaveChangesAsync();
            (kept, setAside, otherAccountsDeleted, movedCourse, keptCourse) = (keptProfile.Id, setAsideProfile.Id, omarDeleted.Id, onSetAside.Id, onKept.Id);
        }

        // What the first migration left: the second profile hidden with no deletion time. Omar has no live profile, so his
        // hidden one is not a set-aside duplicate and must stay as it is.
        await using (var db = database.NewContext())
        {
            await db.Database.ExecuteSqlAsync($"UPDATE [InstructorProfiles] SET [IsDeleted] = 1 WHERE [Id] IN ({setAside}, {otherAccountsDeleted})");
            await db.Database.ExecuteSqlAsync($"UPDATE [InstructorProfiles] SET [ApplicationUserId] = 'sara' WHERE [Id] = {setAside}");
            Assert.Equal(2, await db.InstructorProfiles.IgnoreQueryFilters().CountAsync(p => p.IsDeleted && p.DeletedAtUtc == null));
        }

        await RunTheMigrationAsync(database);

        await using var check = database.NewContext();
        var courses = await check.Courses.ToDictionaryAsync(c => c.Id);
        Assert.Equal(kept, courses[movedCourse].InstructorProfileId);
        Assert.Equal(kept, courses[keptCourse].InstructorProfileId);
        Assert.Equal(3.5m, (await check.InstructorProfiles.SingleAsync(p => p.Id == kept)).AverageRating);

        var profiles = await check.InstructorProfiles.IgnoreQueryFilters().ToDictionaryAsync(p => p.Id);
        Assert.NotNull(profiles[setAside].DeletedAtUtc);
        Assert.Equal("migration:MoveCoursesOffSetAsideProfiles", profiles[setAside].DeletedBy);
        Assert.Null(profiles[otherAccountsDeleted].DeletedAtUtc);

        // Running it again changes nothing (the stamped rows are no longer set-aside).
        await RunTheMigrationAsync(database);
        Assert.Equal(kept, (await check.Courses.AsNoTracking().SingleAsync(c => c.Id == movedCourse)).InstructorProfileId);
    }

    [Fact]
    public async Task TheMigration_WithNothingSetAside_ChangesNothing()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid profileId, courseId;
        await using (var db = database.NewContext())
        {
            db.Users.Add(new ApplicationUser { Id = "lina", UserName = "l@academy.test", Email = "l@academy.test" });
            var category = new Category("Engineering", "الهندسة", "engineering");
            var profile = new InstructorProfile("Lina", "لينا", "T", "ل", "B", "ن", "B", "ن", null, "lina");
            var course = new Course("Lina's course", "دورة لينا", "linas-course", "Valid description here.", "وصف صالح هنا.",
                10m, "/t.jpg", Video, category.Id, profile.Id, false, 0, 60, CourseStatus.Published);
            db.AddRange(category, profile, course);
            await db.SaveChangesAsync();
            (profileId, courseId) = (profile.Id, course.Id);
        }

        await RunTheMigrationAsync(database);

        await using var check = database.NewContext();
        Assert.Equal(profileId, (await check.Courses.SingleAsync(c => c.Id == courseId)).InstructorProfileId);
        Assert.False((await check.InstructorProfiles.IgnoreQueryFilters().SingleAsync(p => p.Id == profileId)).IsDeleted);
    }

    /// <summary>
    /// Runs the MoveCoursesOffSetAsideProfiles migration's own Up operations on the SQLite database, as
    /// "dotnet ef database update" would, rather than calling the repair helper directly.
    /// </summary>
    private static async Task RunTheMigrationAsync(SqliteTestDatabase database)
    {
        await using var db = database.NewContext();
        var migration = new MoveCoursesOffSetAsideProfiles { ActiveProvider = db.Database.ProviderName ?? "Microsoft.EntityFrameworkCore.Sqlite" };
        var commands = db.GetService<IMigrationsSqlGenerator>().Generate(migration.UpOperations, db.Model);

        Assert.NotEmpty(commands);
        foreach (var command in commands)
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
    }
}
