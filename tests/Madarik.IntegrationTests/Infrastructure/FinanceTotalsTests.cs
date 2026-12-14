using Madarik.Application.Features.Classroom.Queries;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>The finance page totals cover every paid order, not only the 100 rows it lists; the export lists them all.</summary>
public sealed class FinanceTotalsTests
{
    [Fact]
    public async Task Totals_CoverEveryPaidOrder_TheExportListsThemAll()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            db.Users.Add(new ApplicationUser { Id = "instructor-id", UserName = "i@academy.test", Email = "i@academy.test" });
            var category = new Category("Engineering", "الهندسة", "engineering");
            var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", null, "instructor-id");
            var course = new Course("Clean Code", "كود نظيف", "clean-code", "Valid description here.", "وصف صالح هنا.",
                10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
            db.AddRange(category, instructor, course);
            for (var i = 0; i < 150; i++)
            {
                db.Users.Add(new ApplicationUser { Id = $"s{i}", UserName = $"s{i}@academy.test", Email = $"s{i}@academy.test" });
                var order = new Order($"s{i}", course.Id, 10m, $"s{i}@academy.test");
                order.MarkAsPaid($"DEMO-{i}", TestClock.NowUtc.AddMinutes(-i));
                db.Add(order);
            }
            await db.SaveChangesAsync();
        }

        await using var context = database.NewContext();
        var handler = new GetFinancialLedgerQueryHandler(context, database.Clock);

        var page = await handler.Handle(new GetFinancialLedgerQuery(), default);
        Assert.Equal(150, page.TotalPaidOrdersCount);
        Assert.Equal(1500m, page.GrossRevenue);
        Assert.Equal(300m, page.PlatformFeeTotal);
        Assert.Equal(1200m, page.InstructorNetPayoutTotal);
        Assert.Equal(GetFinancialLedgerQuery.PageRowLimit, page.RecentOrders.Count);

        var export = await handler.Handle(new GetFinancialLedgerQuery(null, GetFinancialLedgerQuery.ExportRowLimit), default);
        Assert.Equal(150, export.RecentOrders.Count);
        Assert.Equal(export.GrossRevenue, export.RecentOrders.Sum(o => o.GrossAmount));
    }
}
