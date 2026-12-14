using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Categories.Commands.DeleteCategory;
using Madarik.Application.Features.Instructors.Commands.DeleteInstructor;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// Deleting a category or instructor that still has courses used to hide their pages (404), and an admin deleting an account used to wipe the instructor profile
/// even when Identity refused to delete the account. Runs on SQLite (real transactions and ExecuteDelete).
/// </summary>
public sealed class DeletesKeepLiveContentReachableTests
{
    private static async Task<(Category Category, InstructorProfile Instructor)> SeedAsync(SqliteTestDatabase database, bool withCourse)
    {
        await using var db = database.NewContext();
        db.Users.Add(new ApplicationUser { Id = "instructor-id", UserName = "i@academy.test", Email = "i@academy.test" });
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", null, "instructor-id");
        db.AddRange(category, instructor);
        if (withCourse)
            db.Add(new Course("Clean Code", "كود نظيف", "clean-code", "Valid description here.", "وصف صالح هنا.",
                10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published));
        await db.SaveChangesAsync();
        return (category, instructor);
    }

    [Fact]
    public async Task ACategoryWithCourses_IsNotDeleted()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var (category, _) = await SeedAsync(database, withCourse: true);

        await using var db = database.NewContext();
        await Assert.ThrowsAsync<BusinessRuleException>(() => new DeleteCategoryCommandHandler(db).Handle(new(category.Id), default).AsTask());
        Assert.False((await database.NewContext().Categories.SingleAsync()).IsDeleted);
    }

    [Fact]
    public async Task AnInstructorWithCourses_IsNotDeleted_AnEmptyOneIs()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var (_, instructor) = await SeedAsync(database, withCourse: true);

        await using (var db = database.NewContext())
            await Assert.ThrowsAsync<BusinessRuleException>(() => new DeleteInstructorCommandHandler(db).Handle(new(instructor.Id), default).AsTask());

        await using var empty = await SqliteTestDatabase.CreateAsync();
        var (_, lonely) = await SeedAsync(empty, withCourse: false);
        await using (var db = empty.NewContext())
            Assert.True(await new DeleteInstructorCommandHandler(db).Handle(new(lonely.Id), default));
    }

    private sealed class RefusingAccounts : IIdentityAccountAdminService
    {
        public Task<AdminUsersPageDto> ListUsersAsync(string? search, int page, int pageSize, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IdentityUserSummary?> FindAsync(string userId, CancellationToken ct = default)
            => Task.FromResult<IdentityUserSummary?>(new(userId, "i@academy.test", "I", "م"));
        public Task<bool> IsInRoleAsync(string userId, string role, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> IsLockedOutAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IdentityUserSummary?> ConfirmEmailAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IdentityUserSummary?> ResetTwoFactorAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IdentityUserSummary?> SetLockoutAsync(string userId, DateTimeOffset? lockoutEndUtc, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(string userId, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> AnonymizeAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task ARefusedAccountDelete_KeepsTheInstructorProfile()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedAsync(database, withCourse: false);

        await using (var db = database.NewContext())
        {
            var result = await new DeleteUserAccountCommandHandler(new RefusingAccounts(), db, TestUser.Admin(),
                TestSessions.Tracker(database.Clock), new NoLiveSessions(), new RecordingAudit(), database.Clock)
                .Handle(new DeleteUserAccountCommand("instructor-id"), default);
            Assert.Equal(UserAccountOutcome.Blocked, result.Outcome);
        }

        await using var check = database.NewContext();
        Assert.Single(await check.InstructorProfiles.IgnoreQueryFilters().ToListAsync());
    }
}
