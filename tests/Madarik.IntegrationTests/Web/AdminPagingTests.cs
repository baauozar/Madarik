using Madarik.Application.Common.Paging;
using Madarik.Application.Features.Admin;
using Madarik.Domain.Entities;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// Admin pages (messages, leads, registrations, instructor applications) used to crash the site with a StackOverflow:
/// a duplicate internal Paging class in the same namespace called itself endlessly.
/// </summary>
public sealed class AdminPagingTests
{
    private static AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Paging_{Guid.NewGuid():N}").Options);

    [Fact]
    public async Task AdminMessagesPage_EmptyInbox_ReturnsOnePage()
    {
        var result = await new GetAdminMessagesPageQueryHandler(NewDb(), TestUser.Admin())
            .Handle(new GetAdminMessagesPageQuery(Page: 3, PageSize: 1000), CancellationToken.None);

        Assert.Empty(result.Items);
        Assert.Equal(1, result.CurrentPage);
        Assert.Equal(1, result.TotalPages);
        Assert.Equal(Paging.MaxPageSize, result.PageSize);
    }

    [Fact]
    public async Task AdminMessagesPage_PageBeyondLast_IsClampedToLastPage()
    {
        var db = NewDb();
        for (var i = 0; i < 12; i++)
            db.ContactMessages.Add(new ContactMessage($"Sender {i}", "0500000000", $"s{i}@example.com", "Subject", "Message body"));
        await db.SaveChangesAsync();

        var result = await new GetAdminMessagesPageQueryHandler(db, TestUser.Admin())
            .Handle(new GetAdminMessagesPageQuery(Page: 99, PageSize: 5), CancellationToken.None);

        Assert.Equal(3, result.TotalPages);
        Assert.Equal(3, result.CurrentPage);
        Assert.Equal(2, result.Items.Count);
    }

    [Fact]
    public async Task AdminEnrollmentsPage_NoEnrollments_ReturnsOnePage()
    {
        var result = await new GetAdminEnrollmentsPageQueryHandler(NewDb())
            .Handle(new GetAdminEnrollmentsPageQuery(null, null, Page: 2), CancellationToken.None);

        Assert.Empty(result.Items);
        Assert.Equal(1, result.Page);
        Assert.Equal(1, result.TotalPages);
    }

    [Fact]
    public async Task InstructorApplicationsPage_NoApplications_ReturnsOnePage()
    {
        var result = await new GetInstructorApplicationsPageQueryHandler(NewDb())
            .Handle(new GetInstructorApplicationsPageQuery(null, Page: 1, PageSize: 20), CancellationToken.None);

        Assert.Empty(result.Items);
        Assert.Equal(1, result.TotalPages);
    }

    [Theory]
    [InlineData(0, 25, 1)]
    [InlineData(25, 25, 1)]
    [InlineData(26, 25, 2)]
    [InlineData(10, 0, 10)]
    public void TotalPages_IsAtLeastOne(int total, int size, int expected)
        => Assert.Equal(expected, Paging.TotalPages(total, size));

    [Fact]
    public void Skip_HugePage_DoesNotOverflowToNegative()
        => Assert.Equal(int.MaxValue, Paging.Skip(int.MaxValue, 100));

    [Fact]
    public async Task CountPageAsync_ClampsAHugePage_ToTheLastOne()
    {
        // All paged queries go through the same helper.
        await using var db = NewDb();
        db.AddRange(Enumerable.Range(1, 12).Select(i => new Category($"C{i}", $"ت{i}", $"c-{i}")));
        await db.SaveChangesAsync();

        var window = await db.Categories.AsNoTracking().CountPageAsync(int.MaxValue, 5, CancellationToken.None);
        Assert.Equal((3, 12, 3, 10), (window.Page, window.Total, window.TotalPages, window.Skip));

        var lastPage = await db.Categories.AsNoTracking().OrderBy(c => c.Slug).Page(window).ToListAsync();
        Assert.Equal(2, lastPage.Count);
    }
}
