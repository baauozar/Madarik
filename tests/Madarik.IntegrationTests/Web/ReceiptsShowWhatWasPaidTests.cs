using Madarik.Application.Features.Student;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// A receipt shows the amount stored on the order (after the coupon), never the course's price today: the price can
/// change after the purchase, and the receipt must still say what was paid.
/// </summary>
public sealed class ReceiptsShowWhatWasPaidTests
{
    [Fact]
    public async Task Receipt_ShowsTheStoredOrderTotal_NotTheCurrentPrice()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Receipt_{Guid.NewGuid():N}").Options);
        var category = new Category("Cat", "تصنيف", $"cat-{Guid.NewGuid():N}");
        var instructor = new InstructorProfile("Ola", "علا", "T", "ل", "B", "ن", "B", "ن", null, "teacher");
        var course = new Course("Course", "دورة", $"course-{Guid.NewGuid():N}", "Valid description here.", "وصف صالح هنا.",
            49.99m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id);
        var order = new Order("student-1", course.Id, 39.50m, "s@academy.test", "save20");
        order.MarkAsPaid("DEMO-1", TestClock.NowUtc);
        db.AddRange(category, instructor, course, order);
        await db.SaveChangesAsync();

        var receipt = await new GetOrderReceiptQueryHandler(db, new TestUser("student-1", AppRoles.Student), BlankUserDirectory.Instance)
            .Handle(new GetOrderReceiptQuery(order.Id), default);

        Assert.NotNull(receipt);
        Assert.Equal(39.50m, receipt.TotalPaid);
        Assert.Equal("SAVE20", receipt.AppliedCouponCode);

        // Someone else's order is not found, not shown.
        Assert.Null(await new GetOrderReceiptQueryHandler(db, new TestUser("student-2", AppRoles.Student), BlankUserDirectory.Instance)
            .Handle(new GetOrderReceiptQuery(order.Id), default));
    }
}
