using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Checkout;
using Madarik.Application.Features.Courses;
using Madarik.Application.Features.Courses.Commands.CreateReview;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.Infrastructure;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// SEC-01: an approved instructor keeps the Student role, so they could enrol in their own course (one more student) and
/// rate it. Checkout, the checkout preview and the review are refused as "not found"; an admin who owns a course and
/// another instructor are not affected. On SQLite: the checkout runs in a transaction.
/// </summary>
public sealed class CourseOwnerCannotEnrollOrReviewTests
{
    private static async Task<(Guid OwnCourse, Guid AdminCourse)> SeedAsync(AppDbContext db)
    {
        foreach (var id in new[] { "owner", "other-instructor", "admin-owner" })
            db.Users.Add(new ApplicationUser { Id = id, UserName = $"{id}@academy.test", Email = $"{id}@academy.test" });
        var category = new Category("Engineering", "الهندسة", "engineering");
        var owner = new InstructorProfile("O", "م", "T", "ل", "B", "ن", "B", "ن", null, "owner");
        var adminProfile = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", null, "admin-owner");
        db.AddRange(category, owner, adminProfile);
        await db.SaveChangesAsync();
        var own = new Course("Own", "خاصة", "own", "Valid description here.", "وصف صالح هنا.", 0m, "/t.jpg",
            "https://player.vimeo.com/video/67957799", category.Id, owner.Id, status: CourseStatus.Published);
        var adminCourse = new Course("Admin", "إدارة", "admin-course", "Valid description here.", "وصف صالح هنا.", 0m, "/t.jpg",
            "https://player.vimeo.com/video/67957799", category.Id, adminProfile.Id, status: CourseStatus.Published);
        db.AddRange(own, adminCourse);
        await db.SaveChangesAsync();
        return (own.Id, adminCourse.Id);
    }

    private static ValueTask<Guid> EnrollAsync(AppDbContext db, TestUser user, Guid courseId)
        => new ProcessCourseCheckoutCommandHandler(db, BlankUserDirectory.Instance, TestClock.New(), UnlimitedThrottle.Instance, user)
            .Handle(new ProcessCourseCheckoutCommand(user.UserId!, user.Email!, courseId, CouponCode: null) { FreeOnly = true }, default);

    private static ValueTask<Guid> ReviewAsync(AppDbContext db, TestUser user, Guid courseId)
        => new CreateCourseReviewCommandHandler(db, user)
            .Handle(new CreateCourseReviewCommand(courseId, user.UserId!, "Name", 5, "A very good course"), default);

    [Fact]
    public async Task CourseOwner_CannotEnrollOrReviewTheirOwnCourse()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid own, adminCourse;
        await using (var db = database.NewContext()) (own, adminCourse) = await SeedAsync(db);

        var owner = new TestUser("owner", AppRoles.Instructor, AppRoles.Student);
        var other = new TestUser("other-instructor", AppRoles.Instructor, AppRoles.Student);
        var adminOwner = new TestUser("admin-owner", AppRoles.Admin, AppRoles.Instructor);

        // Enrol path (the payment and the checkout page).
        await using (var db = database.NewContext())
        {
            await Assert.ThrowsAsync<NotFoundException>(() => EnrollAsync(db, owner, own).AsTask());
            await Assert.ThrowsAsync<NotFoundException>(() => new GetCheckoutPreviewQueryHandler(db, TestClock.New(), owner)
                .Handle(new GetCheckoutPreviewQuery(own, "SAVE10", owner.Email), default).AsTask());
            Assert.True((await new GetCourseViewerStateQueryHandler(db, owner).Handle(new GetCourseViewerStateQuery(own), default)).IsOwner);
        }

        // Review path: even an enrolment from before they owned the course does not open the review.
        await using (var db = database.NewContext())
        {
            db.Enrollments.Add(new Enrollment("owner", own, "O", "م"));
            await db.SaveChangesAsync();
        }
        await using (var db = database.NewContext())
            await Assert.ThrowsAsync<NotFoundException>(() => ReviewAsync(db, owner, own).AsTask());

        // An admin who owns a course is not blocked; another instructor enrols in and reviews this one.
        await using (var db = database.NewContext())
        {
            Assert.False((await new GetCourseViewerStateQueryHandler(db, adminOwner).Handle(new GetCourseViewerStateQuery(adminCourse), default)).IsOwner);
            await EnrollAsync(db, adminOwner, adminCourse);
        }
        await using (var db = database.NewContext())
            await ReviewAsync(db, adminOwner, adminCourse);
        await using (var db = database.NewContext())
            await EnrollAsync(db, other, own);
        await using (var db = database.NewContext())
            await ReviewAsync(db, other, own);

        await using var check = database.NewContext();
        Assert.Equal(["other-instructor"], await check.CourseReviews.Where(r => r.CourseId == own).Select(r => r.ReviewerUserId).ToListAsync());
        Assert.Equal(1, await check.CourseReviews.CountAsync(r => r.CourseId == adminCourse));
        Assert.Equal(["other-instructor", "owner"],
            await check.Enrollments.Where(e => e.CourseId == own).Select(e => e.StudentUserId).OrderBy(id => id).ToListAsync());
    }

    /// <summary>
    /// The one owner comparison the checkout preview, course management and the draft preview share: ordinal, and never a
    /// match for a blank id or a course whose owner was not loaded.
    /// </summary>
    [Fact]
    public async Task IsOwnedBy_MatchesOnlyTheOwnersExactId()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid own;
        await using (var db = database.NewContext()) (own, _) = await SeedAsync(db);
        await using var read = database.NewContext();
        var withOwner = await read.Courses.AsNoTracking().Include(c => c.InstructorProfile).SingleAsync(c => c.Id == own);
        var withoutOwner = await read.Courses.AsNoTracking().SingleAsync(c => c.Id == own);

        Assert.True(CourseOwnership.IsOwnedBy(withOwner, "owner"));
        Assert.False(CourseOwnership.IsOwnedBy(withOwner, "OWNER"));
        Assert.False(CourseOwnership.IsOwnedBy(withOwner, "other-instructor"));
        Assert.False(CourseOwnership.IsOwnedBy(withOwner, null));
        Assert.False(CourseOwnership.IsOwnedBy(withOwner, ""));
        Assert.False(CourseOwnership.IsOwnedBy(withoutOwner, "owner"));
        Assert.False(CourseOwnership.IsOwnedBy(null, "owner"));
        Assert.False(CourseOwnership.IsOwner(null, null));
        Assert.False(CourseOwnership.IsOwner("", ""));
    }
}
