using Madarik.Domain.Entities;
using Madarik.Domain.Exceptions;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Seeding;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// The demo instructor owns the demo courses even when the catalogue was seeded before that account existed (an older
/// Development database). The e2e "instructor opens the edit page of an own course" depends on it.
/// </summary>
public sealed class DemoInstructorGetsTheDemoCoursesTests
{
    private static AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Seed_{Guid.NewGuid():N}").Options);

    private static Task<int> CoursesOwnedByAsync(AppDbContext db, string userId) =>
        db.Courses.CountAsync(c => db.InstructorProfiles.Any(p => p.Id == c.InstructorProfileId && p.ApplicationUserId == userId));

    [Fact]
    public async Task FreshSeed_GivesTheDemoInstructorCourses()
    {
        await using var db = NewDb();

        await DatabaseSeeder.SeedDemoContentAsync(db, new DemoAccounts("teacher-1", null, []), TestClock.NowUtc);

        Assert.True(await CoursesOwnedByAsync(db, "teacher-1") > 0);
    }

    [Fact]
    public async Task CatalogueSeededWithoutAnInstructor_GivesTheDemoProfileToALaterInstructorAccount()
    {
        await using var db = NewDb();
        await DatabaseSeeder.SeedDemoContentAsync(db, new DemoAccounts(null, null, []), TestClock.NowUtc);

        await DatabaseSeeder.SeedDemoContentAsync(db, new DemoAccounts("teacher-2", null, []), TestClock.NowUtc);

        Assert.True(await CoursesOwnedByAsync(db, "teacher-2") > 0);
    }

    [Fact]
    public async Task DemoProfileOfAnotherAccount_IsNeverMoved()
    {
        await using var db = NewDb();
        await DatabaseSeeder.SeedDemoContentAsync(db, new DemoAccounts("teacher-1", null, []), TestClock.NowUtc);

        await DatabaseSeeder.SeedDemoContentAsync(db, new DemoAccounts("teacher-2", null, []), TestClock.NowUtc);

        Assert.Equal(0, await CoursesOwnedByAsync(db, "teacher-2"));
        Assert.True(await CoursesOwnedByAsync(db, "teacher-1") > 0);
    }

    [Fact]
    public async Task InstructorWithAProfile_KeepsIt_AndTheDemoProfileStaysFree()
    {
        await using var db = NewDb();
        await DatabaseSeeder.SeedDemoContentAsync(db, new DemoAccounts(null, null, []), TestClock.NowUtc);
        db.InstructorProfiles.Add(new InstructorProfile("Own", "خاص", "T", "ت", "S", "م", "B", "ن", null, "teacher-3"));
        await db.SaveChangesAsync();

        await DatabaseSeeder.SeedDemoContentAsync(db, new DemoAccounts("teacher-3", null, []), TestClock.NowUtc);

        Assert.Equal(1, await db.InstructorProfiles.CountAsync(p => p.ApplicationUserId == "teacher-3"));
        Assert.Equal(0, await CoursesOwnedByAsync(db, "teacher-3"));
    }

    [Fact]
    public void AssignToAccount_RefusesAProfileThatBelongsToAnotherAccount()
    {
        var profile = new InstructorProfile("A", "أ", "T", "ت", "S", "م", "B", "ن", null, "teacher-1");

        Assert.Throws<BusinessRuleException>(() => profile.AssignToAccount("teacher-2"));
        profile.AssignToAccount("teacher-1");
        Assert.Equal("teacher-1", profile.ApplicationUserId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void AssignToAccount_RefusesABlankAccountId_AndLeavesTheProfileWithoutOwner(string accountId)
    {
        var profile = new InstructorProfile("A", "أ", "T", "ت", "S", "م", "B", "ن", null);

        Assert.Throws<ArgumentException>(() => profile.AssignToAccount(accountId));
        Assert.Throws<ArgumentNullException>(() => profile.AssignToAccount(null!));
        Assert.Null(profile.ApplicationUserId);
    }
}
