using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Checkout;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// A free course went through a full "One last step" receipt page with "Free / Total Free". The course page now posts
/// straight to the enrollment (ProcessCourseCheckoutCommand with FreeOnly), which refuses a paid course. On SQLite: the
/// checkout runs in a transaction.
/// </summary>
public sealed class FreeCoursesEnrollFromTheCoursePageTests
{
    private sealed class Names : IUserDirectory
    {
        public Task<string?> GetEmailAsync(string userId, CancellationToken ct = default) => Task.FromResult<string?>($"{userId}@academy.test");
        public Task<IReadOnlyList<string>> GetEmailsInRoleAsync(string role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<(string? FullNameEn, string? FullNameAr)> GetDisplayNamesAsync(string userId, CancellationToken ct = default)
            => Task.FromResult<(string?, string?)>(("Sara", "سارة"));
    }

    private static async Task<(Guid Free, Guid Paid)> SeedAsync(AppDbContext db)
    {
        foreach (var id in new[] { "instructor-id", "student" })
            db.Users.Add(new ApplicationUser { Id = id, UserName = $"{id}@academy.test", Email = $"{id}@academy.test" });
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", null, "instructor-id");
        db.AddRange(category, instructor);
        await db.SaveChangesAsync();
        var free = new Course("Free", "مجانية", "free", "Valid description here.", "وصف صالح هنا.", 0m, "/t.jpg",
            "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, status: CourseStatus.Published);
        var paid = new Course("Paid", "مدفوعة", "paid", "Valid description here.", "وصف صالح هنا.", 40m, "/t.jpg",
            "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, status: CourseStatus.Published);
        db.AddRange(free, paid);
        await db.SaveChangesAsync();
        return (free.Id, paid.Id);
    }

    private static ProcessCourseCheckoutCommand FreeEnroll(Guid courseId)
        => new("student", "student@academy.test", courseId, CouponCode: null) { FreeOnly = true };

    [Fact]
    public async Task AFreeCourse_IsEnrolledInOnePost()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid free;
        await using (var db = database.NewContext()) (free, _) = await SeedAsync(db);

        await using (var db = database.NewContext())
            await new ProcessCourseCheckoutCommandHandler(db, new Names(), TestClock.New(), UnlimitedThrottle.Instance, TestUser.Student("student")).Handle(FreeEnroll(free), default);

        await using var check = database.NewContext();
        Assert.True(await check.Enrollments.AnyAsync(e => e.StudentUserId == "student" && e.CourseId == free));
    }

    [Fact]
    public async Task APaidCourse_IsRefused_AndNothingIsCreated()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid paid;
        await using (var db = database.NewContext()) (_, paid) = await SeedAsync(db);

        await using (var db = database.NewContext())
            await Assert.ThrowsAsync<PaymentRequiredException>(() =>
                new ProcessCourseCheckoutCommandHandler(db, new Names(), TestClock.New(), UnlimitedThrottle.Instance, TestUser.Student("student")).Handle(FreeEnroll(paid), default).AsTask());

        await using var check = database.NewContext();
        Assert.False(await check.Enrollments.AnyAsync());
        Assert.False(await check.Orders.AnyAsync());
    }
    /// <summary>A throttle whose key is already held: the first post of a double click is still running.</summary>
    private sealed class HeldThrottle : IRequestThrottle
    {
        public List<string> Keys { get; } = [];
        public Task<ThrottleResult> TryAcquireAsync(string key, TimeSpan window, CancellationToken ct = default)
        { Keys.Add(key); return Task.FromResult(new ThrottleResult(false, window)); }
        public Task ReleaseAsync(string key, CancellationToken ct = default) => Task.CompletedTask;
        public Task<bool> IsHeldAsync(string key, CancellationToken ct = default) => Task.FromResult(true);
    }

    [Fact]
    public async Task AC17_3_ASecondPostWhileTheFirstIsEnrolling_IsRefused_AndEnrollsNothing()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid free;
        await using (var db = database.NewContext()) (free, _) = await SeedAsync(db);
        var throttle = new HeldThrottle();

        await using (var db = database.NewContext())
            await Assert.ThrowsAsync<BusinessRuleException>(() =>
                new ProcessCourseCheckoutCommandHandler(db, new Names(), TestClock.New(), throttle, TestUser.Student("student")).Handle(FreeEnroll(free), default).AsTask());

        Assert.Equal([ProcessCourseCheckoutCommandHandler.LockKey("student", free)], throttle.Keys);
        await using var check = database.NewContext();
        Assert.False(await check.Enrollments.AnyAsync());
    }

    [Fact]
    public async Task AC11_4_EnrollingInASavedCourse_TakesItOffTheSavedList()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid free;
        await using (var db = database.NewContext())
        {
            (free, _) = await SeedAsync(db);
            db.SavedCourses.Add(new SavedCourse("student", free));
            await db.SaveChangesAsync();
        }

        await using (var db = database.NewContext())
            await new ProcessCourseCheckoutCommandHandler(db, new Names(), TestClock.New(), UnlimitedThrottle.Instance, TestUser.Student("student")).Handle(FreeEnroll(free), default);

        await using var check = database.NewContext();
        Assert.False(await check.SavedCourses.IgnoreQueryFilters().AnyAsync());
    }
}
