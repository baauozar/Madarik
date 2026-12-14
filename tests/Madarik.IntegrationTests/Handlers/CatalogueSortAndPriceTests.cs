using Madarik.Application.Features.Courses.DTOs;
using Madarik.Application.Features.Courses.Queries.GetCoursesCatalog;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Repositories;
using Madarik.IntegrationTests.Infrastructure;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Services;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// The catalogue had category chips and search only. It now sorts by newest (default), most enrolled or shortest, and
/// filters free or paid; the output cache keeps only the words the links write. Run on SQLite (real ORDER BY and decimal
/// comparison, not EF InMemory).
/// </summary>
public sealed class CatalogueSortAndPriceTests
{
    private static async Task<(SqliteTestDatabase Db, GetCoursesCatalogQueryHandler Handler)> SeedAsync()
    {
        var clock = TestClock.New();
        var db = await SqliteTestDatabase.CreateAsync(clock);
        await using var context = db.NewContext();
        context.Users.Add(new ApplicationUser { Id = "inst", UserName = "inst@academy.test", Email = "inst@academy.test" });   // a real FK on SQLite
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", null, "inst");
        context.AddRange(category, instructor);
        await context.SaveChangesAsync();

        // Oldest first: (slug, price, enrolled, minutes).
        foreach (var (slug, price, enrolled, minutes) in new[]
                 {
                     ("old-free", 0m, 50, 300),
                     ("mid-paid", 20m, 900, 120),
                     ("new-paid", 35m, 10, 600),
                     ("newest-free", 0m, 200, 45)
                 })
        {
            context.Add(new Course(slug, "دورة " + slug, slug, "Valid description here.", "وصف صالح هنا.", price, "/t.jpg",
                "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, enrolled, minutes, CourseStatus.Published));
            await context.SaveChangesAsync();
            clock.Advance(TimeSpan.FromMinutes(1));
        }

        var cache = new ServiceCollection().AddHybridCache().Services.BuildServiceProvider().GetRequiredService<HybridCache>();
        return (db, new GetCoursesCatalogQueryHandler(new CourseReadRepository(db.NewContext(), cache)));
    }

    private static async Task<string[]> SlugsAsync(GetCoursesCatalogQueryHandler handler, CatalogSort sort, CatalogPrice price)
        => (await handler.Handle(new GetCoursesCatalogQuery(Sort: sort, Price: price), default)).Courses.Select(c => c.Slug).ToArray();

    [Theory]
    [InlineData(CatalogSort.Newest, new[] { "newest-free", "new-paid", "mid-paid", "old-free" })]
    [InlineData(CatalogSort.MostEnrolled, new[] { "mid-paid", "newest-free", "old-free", "new-paid" })]
    [InlineData(CatalogSort.Shortest, new[] { "newest-free", "mid-paid", "old-free", "new-paid" })]
    public async Task TheCatalogue_SortsAsChosen(CatalogSort sort, string[] expected)
    {
        var (db, handler) = await SeedAsync();
        await using var _ = db;

        Assert.Equal(expected, await SlugsAsync(handler, sort, CatalogPrice.Any));
    }

    [Theory]
    [InlineData(CatalogPrice.Free, new[] { "newest-free", "old-free" })]
    [InlineData(CatalogPrice.Paid, new[] { "new-paid", "mid-paid" })]
    public async Task TheCatalogue_FiltersByPrice(CatalogPrice price, string[] expected)
    {
        var (db, handler) = await SeedAsync();
        await using var _ = db;

        var catalog = await handler.Handle(new GetCoursesCatalogQuery(Price: price), default);

        Assert.Equal(expected, catalog.Courses.Select(c => c.Slug).ToArray());
        Assert.Equal(expected.Length, catalog.TotalCount);
        Assert.Equal(price, catalog.Price);
    }

    [Fact]
    public async Task SortAndPrice_Combine()
    {
        var (db, handler) = await SeedAsync();
        await using var _ = db;

        Assert.Equal(["mid-paid", "new-paid"], await SlugsAsync(handler, CatalogSort.Shortest, CatalogPrice.Paid));
    }

    [Theory]
    [InlineData("popular", CatalogSort.MostEnrolled)]
    [InlineData("shortest", CatalogSort.Shortest)]
    [InlineData("newest", CatalogSort.Newest)]
    [InlineData("SHORTEST", CatalogSort.Newest)]
    [InlineData(null, CatalogSort.Newest)]
    public void SortWords_MapToTheOrder(string? word, CatalogSort expected) => Assert.Equal(expected, CatalogOptions.ParseSort(word));

    [Fact]
    public void CatalogueLinks_WriteOnlyTheNonDefaultWords()
    {
        Assert.Equal("/courses", PublicOutputCache.CatalogUrl(null, null, 1));
        Assert.Equal("/courses?sort=shortest&price=free&page=2",
            PublicOutputCache.CatalogUrl(null, null, 2, sort: CatalogSort.Shortest, price: CatalogPrice.Free));
    }

    [Theory]
    [InlineData("?sort=popular", true)]
    [InlineData("?price=paid&sort=shortest", true)]
    [InlineData("?sort=newest", false)]   // the default is never written, so it is not a second key for /courses
    [InlineData("?price=any", false)]
    [InlineData("?sort=cheapest", false)]
    public void TheCache_KeepsOnlyTheWordsTheLinksWrite(string query, bool cacheable)
    {
        var parsed = new Microsoft.AspNetCore.Http.QueryCollection(Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(query));
        Assert.Equal(cacheable, PublicOutputCache.IsCanonicalQuery(parsed));
    }
}
