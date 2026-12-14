using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// Catalog search matches on normalised text (ArabicSearchNormalizer): someone who types without hamza, or with ha instead of ta marbuta, still finds the course.
/// </summary>
public sealed class ArabicCatalogSearchTests
{
    private static async Task<CourseReadRepository> SeedAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"Search_{Guid.NewGuid():N}").Options);
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", "inst");
        db.AddRange(category, instructor,
            new Course("Programming Basics", "أساسيات البرمجة", "basics", "Start programming from zero.", "مقدمة في البرمجة للمبتدئين.",
                10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published),
            new Course("Data Engineering", "هندسة البيانات", "data", "Pipelines and warehouses at scale.", "خطوط البيانات والمستودعات.",
                10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published));
        await db.SaveChangesAsync();

        var cache = new ServiceCollection().AddHybridCache().Services.BuildServiceProvider().GetRequiredService<HybridCache>();
        return new CourseReadRepository(db, cache);
    }

    [Theory]
    [InlineData("اساسيات")]      // no hamza
    [InlineData("أساسيّات")]     // with a shadda
    [InlineData("PROGRAMMING")]  // any case
    public async Task Search_FindsTheCourse_WhateverTheSpelling(string term)
    {
        var repository = await SeedAsync();

        var result = await repository.GetCatalogPagedAsync(null, term, 1, 10);

        Assert.Equal(["basics"], result.Courses.Select(c => c.Slug));
    }

    [Fact]
    public async Task Search_MatchesTaMarbutaWrittenAsHa()
    {
        var repository = await SeedAsync();

        var result = await repository.GetCatalogPagedAsync(null, "هندسه", 1, 10);

        Assert.Equal(["data"], result.Courses.Select(c => c.Slug));
    }

    [Theory]
    [InlineData("Git و\u00A0GitHub")]   // the no-break space the copy keeps after «و» before a Latin word
    [InlineData("Git و\u202FGitHub")]   // a narrow no-break space
    [InlineData("Git و\tGitHub")]      // a tab
    [InlineData("Git و\nGitHub")]      // a line break
    public void Normalize_TurnsAnyWhitespaceIntoAPlainSpace(string stored)
    {
        Assert.Equal("git و github", ArabicSearchNormalizer.Normalize(stored));
        Assert.Contains(ArabicSearchNormalizer.Normalize("git و github"), ArabicSearchNormalizer.Combine("Course", stored), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Search_WithAPlainSpace_FindsATitleWrittenWithANoBreakSpace()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"Search_{Guid.NewGuid():N}").Options);
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", "inst");
        db.AddRange(category, instructor,
            new Course("Git and GitHub", "Git و\u00A0GitHub", "git", "Version control from zero.", "التحكم في النسخ من الصفر.",
                10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published));
        await db.SaveChangesAsync();
        var cache = new ServiceCollection().AddHybridCache().Services.BuildServiceProvider().GetRequiredService<HybridCache>();

        var result = await new CourseReadRepository(db, cache).GetCatalogPagedAsync(null, "git و github", 1, 10);

        Assert.Equal(["git"], result.Courses.Select(c => c.Slug));
    }

    [Fact]
    public void Slug_TreatsANoBreakSpaceAsASpace()
        => Assert.Equal("git-و-github", BilingualSlugGenerator.GenerateSlug("Git و\u00A0GitHub"));
}
