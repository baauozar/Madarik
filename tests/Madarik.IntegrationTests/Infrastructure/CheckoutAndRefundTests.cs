using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Checkout;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// Checkout and refund on SQLite: these paths use transactions and ExecuteUpdate, which EF InMemory does not cover.
/// </summary>
public sealed class CheckoutAndRefundTests
{
    private sealed class NullActivityLogger : IActivityLogger
    {
        public Task LogAsync(string action, string targetEntity, string targetId, string details, CancellationToken ct = default, string? actorUserId = null, string? actorEmail = null) => Task.CompletedTask;
        public Task StageAsync(string action, string targetEntity, string targetId, string details, CancellationToken ct = default, string? actorUserId = null, string? actorEmail = null) => Task.CompletedTask;
    }

    private static readonly Microsoft.Extensions.Options.IOptions<Madarik.Application.Common.Options.AppOptions> AppUrl =
        Microsoft.Extensions.Options.Options.Create(new Madarik.Application.Common.Options.AppOptions { PublicBaseUrl = "https://madarik.example" });

    private sealed class RecordingChatMembership : ICourseChatMembership
    {
        public List<(string UserId, Guid CourseId)> Removed { get; } = [];
        public Task RemoveUserFromCourseAsync(string userId, Guid courseId, CancellationToken ct = default)
        { Removed.Add((userId, courseId)); return Task.CompletedTask; }
    }

    private sealed class FailingChatMembership : ICourseChatMembership
    {
        public Task RemoveUserFromCourseAsync(string userId, Guid courseId, CancellationToken ct = default)
            => throw new InvalidOperationException("Redis is down");
    }

    /// <summary>The name saved on the account: it is what appears on the certificate and the verification page, not the email prefix.</summary>
    private sealed class RegisteredNames : IUserDirectory
    {
        public Task<string?> GetEmailAsync(string userId, CancellationToken ct = default) => Task.FromResult<string?>($"{userId}@academy.test");
        public Task<IReadOnlyList<string>> GetEmailsInRoleAsync(string role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<(string? FullNameEn, string? FullNameAr)> GetDisplayNamesAsync(string userId, CancellationToken ct = default)
            => Task.FromResult<(string?, string?)>(($"Full {userId}", $"الاسم {userId}"));
    }

    private static readonly IUserDirectory Names = new RegisteredNames();

    private static async Task<(Guid CourseId, string Coupon)> SeedAsync(AppDbContext db)
    {
        // Orders, enrollments and instructor profiles reference AspNetUsers (a real FK that EF InMemory never checks).
        foreach (var id in new[] { "instructor-id", "student-a", "student-b" })
            db.Users.Add(new ApplicationUser { Id = id, UserName = $"{id}@academy.test", Email = $"{id}@academy.test" });

        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", "/i.jpg", "instructor-id");
        db.AddRange(category, instructor);
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            100m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
        db.Add(course);
        db.Add(new CouponCode("HALF-ONCE", 50, TestClock.NowUtc.AddDays(30), assignedEmail: null, maxUses: 1));
        await db.SaveChangesAsync();
        return (course.Id, "HALF-ONCE");
    }

    private static ProcessCourseCheckoutCommand Checkout(string user, Guid courseId, string? coupon)
        => new(user, $"{user}@academy.test", courseId, coupon);

    [Fact]
    public async Task Checkout_UsesTheRegisteredFullName_NotTheEmailLocalPart()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid courseId;
        await using (var db = database.NewContext()) (courseId, _) = await SeedAsync(db);

        await using (var db = database.NewContext())
            await new ProcessCourseCheckoutCommandHandler(db, Names, TestClock.New(), UnlimitedThrottle.Instance, TestUser.Student("student")).Handle(Checkout("student-a", courseId, null), default);

        await using (var db = database.NewContext())
        {
            var enrollment = await db.Enrollments.SingleAsync(e => e.StudentUserId == "student-a");
            Assert.Equal("Full student-a", enrollment.StudentDisplayNameEn);
            Assert.Equal("الاسم student-a", enrollment.StudentDisplayNameAr);
        }
    }

    [Fact]
    public async Task SingleUseCoupon_IsReservedOnce_AndTheSecondStudentIsRefused()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid courseId; string coupon;
        await using (var db = database.NewContext()) (courseId, coupon) = await SeedAsync(db);

        await using (var db = database.NewContext())
            await new ProcessCourseCheckoutCommandHandler(db, Names, TestClock.New(), UnlimitedThrottle.Instance, TestUser.Student("student")).Handle(Checkout("student-a", courseId, coupon), default);

        await using (var db = database.NewContext())
            await Assert.ThrowsAsync<BusinessRuleException>(() =>
                new ProcessCourseCheckoutCommandHandler(db, Names, TestClock.New(), UnlimitedThrottle.Instance, TestUser.Student("student")).Handle(Checkout("student-b", courseId, coupon), default).AsTask());

        await using (var db = database.NewContext())
        {
            var savedCoupon = await db.Coupons.SingleAsync();
            Assert.Equal(1, savedCoupon.UsedCount);
            Assert.False(savedCoupon.IsActive);

            var order = await db.Orders.SingleAsync();
            Assert.Equal("student-a", order.StudentUserId);
            Assert.Equal(50m, order.Amount);
            Assert.Equal(1, (await db.Courses.SingleAsync()).EnrolledStudentsCount);
            Assert.False(await db.Enrollments.AnyAsync(e => e.StudentUserId == "student-b"));
        }
    }

    [Fact]
    public async Task AlreadyEnrolled_ReturnsTheEnrollment_WithoutBurningACoupon()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid courseId; string coupon;
        await using (var db = database.NewContext()) (courseId, coupon) = await SeedAsync(db);

        Guid first;
        await using (var db = database.NewContext())
            first = await new ProcessCourseCheckoutCommandHandler(db, Names, TestClock.New(), UnlimitedThrottle.Instance, TestUser.Student("student")).Handle(Checkout("student-a", courseId, null), default);

        Guid second;
        await using (var db = database.NewContext())
            second = await new ProcessCourseCheckoutCommandHandler(db, Names, TestClock.New(), UnlimitedThrottle.Instance, TestUser.Student("student")).Handle(Checkout("student-a", courseId, coupon), default);

        await using (var db = database.NewContext())
        {
            Assert.Equal(first, second);
            Assert.Equal(0, (await db.Coupons.SingleAsync()).UsedCount);
            Assert.Equal(1, await db.Orders.CountAsync());
        }
    }

    [Fact]
    public async Task Refund_ReturnsTheCouponSeat_HidesTheEnrollment_AndDecrementsTheCount()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid courseId; string coupon;
        await using (var db = database.NewContext()) (courseId, coupon) = await SeedAsync(db);
        await using (var db = database.NewContext())
            await new ProcessCourseCheckoutCommandHandler(db, Names, TestClock.New(), UnlimitedThrottle.Instance, TestUser.Student("student")).Handle(Checkout("student-a", courseId, coupon), default);

        Guid orderId;
        await using (var db = database.NewContext())
        {
            orderId = (await db.Orders.SingleAsync()).Id;
            db.CourseReviews.AddRange(
                new CourseReview(courseId, "Student A", "", "Great course", 5, "student-a"),
                new CourseReview(courseId, "Student B", "", "Good course", 3, "student-b"));
            await db.SaveChangesAsync();
        }

        bool refunded;
        var chat = new RecordingChatMembership();
        await using (var db = database.NewContext())
            refunded = await new RefundOrderCommandHandler(db, TestUser.Admin(), new NullActivityLogger(), chat, AppUrl, TestClock.New(), Names, NullLogger<RefundOrderCommandHandler>.Instance, new RecordingCertificatePdfs()).Handle(new RefundOrderCommand(orderId, "test", false, null, null), default);
        Assert.Equal([("student-a", courseId)], chat.Removed); // dropped from the live course lounge

        await using (var db = database.NewContext())
        {
            Assert.True(refunded);
            Assert.NotEqual(OrderStatus.Paid, (await db.Orders.SingleAsync()).Status);
            var savedCoupon = await db.Coupons.SingleAsync();
            Assert.Equal(0, savedCoupon.UsedCount);
            Assert.True(savedCoupon.IsActive);                                         // the exhausted single-use coupon is usable again
            // The bodies are encrypted at rest, so they are read and decrypted before the search (SQL cannot search them).
            var mails = await db.OutboxMessages.AsNoTracking().ToListAsync();
            Assert.Contains(mails, m => m.ContentJson.Contains("https://madarik.example/courses"));
            Assert.False(await db.Enrollments.AnyAsync());                         // hidden by the soft-delete filter
            Assert.True(await db.Enrollments.IgnoreQueryFilters().AnyAsync(e => e.IsDeleted));
            Assert.Equal(0, (await db.Courses.SingleAsync()).EnrolledStudentsCount);
            Assert.Contains(mails, m => m.ContentJson.Contains("student-a@academy.test")); // refund email queued
            Assert.Equal(["student-b"], await db.CourseReviews.Select(r => r.ReviewerUserId).ToListAsync()); // the refunded student's review is withdrawn
            Assert.Equal(1, (await db.Courses.SingleAsync()).ReviewsCount);
        }

        // a second refund of the same order is a no-op
        await using (var db = database.NewContext())
            Assert.False(await new RefundOrderCommandHandler(db, TestUser.Admin(), new NullActivityLogger(), new RecordingChatMembership(), AppUrl, TestClock.New(), Names, NullLogger<RefundOrderCommandHandler>.Instance, new RecordingCertificatePdfs()).Handle(new RefundOrderCommand(orderId, null, false, null, null), default));
    }

    [Fact]
    public async Task Refund_RemovesTheCachedPdf_OfTheRevokedCertificate()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid courseId;
        await using (var db = database.NewContext()) (courseId, _) = await SeedAsync(db);
        await using (var db = database.NewContext())
            await new ProcessCourseCheckoutCommandHandler(db, Names, TestClock.New(), UnlimitedThrottle.Instance, TestUser.Student("student")).Handle(Checkout("student-a", courseId, null), default);

        Guid orderId;
        string code;
        await using (var db = database.NewContext())
        {
            orderId = (await db.Orders.SingleAsync()).Id;
            var enrollment = await db.Enrollments.SingleAsync();
            enrollment.MarkCompleted(TestClock.NowUtc);
            await db.SaveChangesAsync();
            code = enrollment.CertificateVerificationCode!;
        }

        var certificates = new RecordingCertificatePdfs();
        await using (var db = database.NewContext())
            Assert.True(await new RefundOrderCommandHandler(db, TestUser.Admin(), new NullActivityLogger(), new RecordingChatMembership(), AppUrl, TestClock.New(), Names, NullLogger<RefundOrderCommandHandler>.Instance, certificates)
                .Handle(new RefundOrderCommand(orderId, null, false, null, null), default));

        Assert.Equal([code], certificates.Removed);
    }

    [Fact]
    public async Task Refund_WithoutACertificate_RemovesNoPdf()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid courseId;
        await using (var db = database.NewContext()) (courseId, _) = await SeedAsync(db);
        await using (var db = database.NewContext())
            await new ProcessCourseCheckoutCommandHandler(db, Names, TestClock.New(), UnlimitedThrottle.Instance, TestUser.Student("student")).Handle(Checkout("student-a", courseId, null), default);

        Guid orderId;
        await using (var db = database.NewContext()) orderId = (await db.Orders.SingleAsync()).Id;

        var certificates = new RecordingCertificatePdfs();
        await using (var db = database.NewContext())
            await new RefundOrderCommandHandler(db, TestUser.Admin(), new NullActivityLogger(), new RecordingChatMembership(), AppUrl, TestClock.New(), Names, NullLogger<RefundOrderCommandHandler>.Instance, certificates)
                .Handle(new RefundOrderCommand(orderId, null, false, null, null), default);

        Assert.Empty(certificates.Removed);
    }

    [Fact]
    public async Task Refund_StillSucceeds_WhenTheLiveLoungeCannotBeReached()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid courseId;
        await using (var db = database.NewContext()) (courseId, _) = await SeedAsync(db);
        await using (var db = database.NewContext())
            await new ProcessCourseCheckoutCommandHandler(db, Names, TestClock.New(), UnlimitedThrottle.Instance, TestUser.Student("student")).Handle(Checkout("student-a", courseId, null), default);

        Guid orderId;
        await using (var db = database.NewContext()) orderId = (await db.Orders.SingleAsync()).Id;

        await using (var db = database.NewContext())
            Assert.True(await new RefundOrderCommandHandler(db, TestUser.Admin(), new NullActivityLogger(), new FailingChatMembership(), AppUrl, TestClock.New(), Names, NullLogger<RefundOrderCommandHandler>.Instance, new RecordingCertificatePdfs())
                .Handle(new RefundOrderCommand(orderId, null, false, null, null), default));

        await using (var db = database.NewContext())
            Assert.NotEqual(OrderStatus.Paid, (await db.Orders.SingleAsync()).Status);
    }

    [Fact]
    public async Task PaidOrderWithoutEnrollment_IsRecovered_AndCounted()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid courseId;
        await using (var db = database.NewContext())
        {
            (courseId, _) = await SeedAsync(db);
            var order = new Order("student-a", courseId, 100m, "student-a@academy.test");
            order.MarkAsPaid("DEMO-RECOVER", TestClock.NowUtc);
            db.Orders.Add(order);
            await db.SaveChangesAsync();
        }

        await using (var db = database.NewContext())
            await new ProcessCourseCheckoutCommandHandler(db, Names, TestClock.New(), UnlimitedThrottle.Instance, TestUser.Student("student")).Handle(Checkout("student-a", courseId, null), default);

        await using (var db = database.NewContext())
        {
            Assert.Single(await db.Enrollments.ToListAsync());
            Assert.Equal(1, await db.Orders.CountAsync());                // no second order
            Assert.Equal(1, (await db.Courses.SingleAsync()).EnrolledStudentsCount);
        }
    }
}
