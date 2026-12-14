using System.Text.Json;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Classroom.Queries;
using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Events;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// Refund policy: within 14 days of the order and less than 20% completed. The admin decides (no hard block); the refund
/// page shows the order age, the completion and whether the order is outside the policy. The refund email never says that
/// money was returned (payments are a demo).
/// </summary>
public sealed class RefundPolicyTests
{
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(14, 19, false)]   // day 14 and 19%: inside
    [InlineData(15, 0, true)]     // day 15: outside
    [InlineData(0, 20, true)]     // 20%: outside
    [InlineData(15, 20, true)]
    public void Policy_Day14AndBelow20PercentAreInside(int ageDays, int completion, bool outside)
        => Assert.Equal(outside, RefundPolicy.IsOutsidePolicy(ageDays, completion));

    [Fact]
    public void OrderAge_CountsWholeDaysSinceTheOrder()
    {
        var ordered = TestClock.NowUtc;

        Assert.Equal(14, RefundPolicy.OrderAgeDays(ordered, ordered.AddDays(15).AddTicks(-1)));
        Assert.Equal(15, RefundPolicy.OrderAgeDays(ordered, ordered.AddDays(15)));
        Assert.Equal(0, RefundPolicy.OrderAgeDays(ordered, ordered.AddHours(-1)));
    }

    private static AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Refund_{Guid.NewGuid():N}").Options);

    private static async Task<Guid> PaidOrderAsync(AppDbContext db, Course course, string student, int daysAgo, int progress)
    {
        var order = new Order(student, course.Id, 100m, $"{student}@academy.test");
        order.MarkAsPaid($"DEMO-{student}", TestClock.NowUtc.AddDays(-daysAgo));
        order.CreatedAtUtc = TestClock.NowUtc.AddDays(-daysAgo);
        var enrollment = new Enrollment(student, student, course.Id);
        enrollment.UpdateProgress(progress, TestClock.NowUtc);
        db.AddRange(order, enrollment);
        await db.SaveChangesAsync();
        return order.Id;
    }

    [Fact]
    public async Task AdminLedger_ShowsOrderAgeCompletionAndPolicy_ForEachOrder()
    {
        await using var db = NewDb();
        var category = new Category("Eng", "هندسة", "eng");
        var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", "inst");
        var course = new Course("Course", "دورة", "course", "Valid description.", "وصف صالح للدورة.",
            100m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
        db.AddRange(category, instructor, course);
        var inside = await PaidOrderAsync(db, course, "inside", daysAgo: 14, progress: 19);
        var late = await PaidOrderAsync(db, course, "late", daysAgo: 15, progress: 0);
        var progressed = await PaidOrderAsync(db, course, "progressed", daysAgo: 1, progress: 20);

        var ledger = await new GetFinancialLedgerQueryHandler(db, TestClock.New()).Handle(new GetFinancialLedgerQuery(), default);

        var rows = ledger.RecentOrders.ToDictionary(o => o.OrderId);
        Assert.Equal((14, 19, false), (rows[inside].OrderAgeDays, rows[inside].CompletionPercent, rows[inside].IsOutsidePolicy));
        Assert.Equal((15, 0, true), (rows[late].OrderAgeDays, rows[late].CompletionPercent, rows[late].IsOutsidePolicy));
        Assert.Equal((1, 20, true), (rows[progressed].OrderAgeDays, rows[progressed].CompletionPercent, rows[progressed].IsOutsidePolicy));
    }

    [Fact]
    public async Task AdminLedger_CountsTheOrderAge_FromThePaymentDate_NotFromWhenTheOrderWasCreated()
    {
        await using var db = NewDb();
        var category = new Category("Eng", "هندسة", "eng");
        var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", "inst");
        var course = new Course("Course", "دورة", "course", "Valid description.", "وصف صالح للدورة.",
            100m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
        // Created 20 days ago (outside the window if counted from creation), paid 3 days ago.
        var order = new Order("late-payer", course.Id, 100m, "late-payer@academy.test");
        order.MarkAsPaid("DEMO-late-payer", TestClock.NowUtc.AddDays(-3));
        order.CreatedAtUtc = TestClock.NowUtc.AddDays(-20);
        db.AddRange(category, instructor, course, order, new Enrollment("late-payer", "late-payer", course.Id));
        await db.SaveChangesAsync();

        var ledger = await new GetFinancialLedgerQueryHandler(db, TestClock.New()).Handle(new GetFinancialLedgerQuery(), default);

        var row = Assert.Single(ledger.RecentOrders);
        Assert.Equal((3, false), (row.OrderAgeDays, row.IsOutsidePolicy));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task InstructorLedger_WithABlankInstructorId_ShowsNoOrders_NotThePlatformsOrders(string blankId)
    {
        await using var db = NewDb();
        var category = new Category("Eng", "هندسة", "eng");
        var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", "inst");
        var course = new Course("Course", "دورة", "course", "Valid description.", "وصف صالح للدورة.",
            100m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
        db.AddRange(category, instructor, course);
        await PaidOrderAsync(db, course, "buyer", daysAgo: 1, progress: 0);
        var handler = new GetFinancialLedgerQueryHandler(db, TestClock.New());

        var blank = await handler.Handle(new GetFinancialLedgerQuery(blankId), default);

        Assert.Equal(0, blank.TotalPaidOrdersCount);
        Assert.Empty(blank.RecentOrders);
        Assert.Equal(0m, blank.GrossRevenue);
        // The owner and the admin (null) still see the order.
        Assert.Equal(1, (await handler.Handle(new GetFinancialLedgerQuery("inst"), default)).TotalPaidOrdersCount);
        Assert.Equal(1, (await handler.Handle(new GetFinancialLedgerQuery(null), default)).TotalPaidOrdersCount);
    }

    private sealed class NullActivityLogger : IActivityLogger
    {
        public Task LogAsync(string action, string targetEntity, string targetId, string details, CancellationToken ct = default, string? actorUserId = null, string? actorEmail = null) => Task.CompletedTask;
        public Task StageAsync(string action, string targetEntity, string targetId, string details, CancellationToken ct = default, string? actorUserId = null, string? actorEmail = null) => Task.CompletedTask;
    }

    private sealed class NoChat : ICourseChatMembership
    {
        public Task RemoveUserFromCourseAsync(string userId, Guid courseId, CancellationToken ct = default) => Task.CompletedTask;
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(false, "Asked within the window")]
    public async Task RefundEmail_SaysItIsADemo_AndNeverThatMoneyWasReturned(bool arabic, string? reason)
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid orderId;
        await using (var db = database.NewContext())
        {
            db.Users.Add(new Madarik.Infrastructure.Identity.ApplicationUser { Id = "inst", UserName = "inst@academy.test", Email = "inst@academy.test" });
            db.Users.Add(new Madarik.Infrastructure.Identity.ApplicationUser { Id = "buyer", UserName = "buyer@academy.test", Email = "buyer@academy.test" });
            var category = new Category("Eng", "هندسة", "eng");
            var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", "inst");
            var course = new Course("Course", "دورة", "course", "Valid description.", "وصف صالح للدورة.",
                100m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
            db.AddRange(category, instructor, course);
            await db.SaveChangesAsync();
            orderId = await PaidOrderAsync(db, course, "buyer", daysAgo: 2, progress: 0);
        }

        await using (var db = database.NewContext())
            Assert.True(await new RefundOrderCommandHandler(db, TestUser.Admin(), new NullActivityLogger(), new NoChat(),
                Microsoft.Extensions.Options.Options.Create(new Madarik.Application.Common.Options.AppOptions { PublicBaseUrl = "https://madarik.example" }),
                TestClock.New(), BlankUserDirectory.Instance, NullLogger<RefundOrderCommandHandler>.Instance, new RecordingCertificatePdfs())
                .Handle(new RefundOrderCommand(orderId, reason, arabic, null, null), default));

        await using (var db = database.NewContext())
        {
            var mail = JsonSerializer.Deserialize<EmailRequestedDomainEvent>((await db.OutboxMessages.SingleAsync()).ContentJson)!;
            var html = System.Net.WebUtility.HtmlDecode(mail.HtmlBody);
            Assert.Contains(arabic ? "هذا موقع تجريبي، فلم يتحرك أي مبلغ." : "This is a demo, so no money moved.", html);
            Assert.DoesNotContain("We refunded your payment", html);
            Assert.DoesNotContain("أعدنا لك المبلغ", html);
            Assert.DoesNotContain("100.00 USD refunded", html);
        }
    }

    // The reminder writes the numbers out (Arabic counted nouns change with the number), so it must follow the constants.
    [Theory]
    [InlineData("SharedResource.ar.resx")]
    [InlineData("SharedResource.en.resx")]
    public void PolicyReminderText_StatesTheSameDaysAndPercentAsRefundPolicy(string file)
    {
        var reminder = RepoPaths.LoadResx(file).Single(e => e.Key == "AdminAuditAndFinanceIndex_PolicyReminder").Value;

        Assert.Contains($" {RefundPolicy.WindowDays} ", reminder, StringComparison.Ordinal);
        Assert.Contains($" {RefundPolicy.CompletionLimitPercent}% ", reminder, StringComparison.Ordinal);
    }
}
