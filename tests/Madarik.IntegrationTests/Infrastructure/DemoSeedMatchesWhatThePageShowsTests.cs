using Madarik.Domain.Common;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Seeding;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// The demo catalogue read «★ 5.0 (0)» next to a visible review (the seeder added a review without the stored counter),
/// showed an English-only review on the Arabic course page and a Latin author name in the Arabic journal.
/// </summary>
public sealed class DemoSeedMatchesWhatThePageShowsTests
{
    private static async Task<AppDbContext> SeededDbAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"SeedShown_{Guid.NewGuid():N}").Options);
        await DatabaseSeeder.SeedDemoContentAsync(db, DemoSeedAccounts.All(), TestClock.NowUtc);
        return db;
    }

    [Fact]
    public async Task EverySeededCourse_CountsTheReviewsAndStudentsItHas()
    {
        await using var db = await SeededDbAsync();

        foreach (var course in await db.Courses.ToListAsync())
        {
            Assert.Equal(await db.CourseReviews.CountAsync(r => r.CourseId == course.Id), course.ReviewsCount);
            Assert.Equal(await db.Enrollments.CountAsync(e => e.CourseId == course.Id), course.EnrolledStudentsCount);
        }
    }

    [Fact]
    public async Task EveryInstructorRating_IsTheAverageOfTheirCourseReviews()
    {
        await using var db = await SeededDbAsync();

        foreach (var profile in await db.InstructorProfiles.ToListAsync())
        {
            var ratings = await db.CourseReviews
                .Where(r => db.Courses.Any(c => c.Id == r.CourseId && c.InstructorProfileId == profile.Id))
                .Select(r => r.Rating)
                .ToListAsync();
            Assert.NotEmpty(ratings);
            Assert.Equal(Math.Round((decimal)ratings.Average(), 2), profile.AverageRating);
        }
    }

    [Fact]
    public async Task SeededReviewsAndArticles_HaveArabicForTheArabicPages()
    {
        await using var db = await SeededDbAsync();

        Assert.Contains(await db.CourseReviews.ToListAsync(), r => r.Comment.Any(c => c is >= '؀' and <= 'ۿ'));
        Assert.All(await db.BlogPosts.ToListAsync(), p => Assert.False(string.IsNullOrWhiteSpace(p.AuthorNameAr)));
    }

    [Fact]
    public async Task SeededArabicText_UsesWesternDigits()
    {
        await using var db = await SeededDbAsync();

        var arabic = (await db.Courses.Select(c => c.TitleAr + c.DescriptionAr).ToListAsync())
            .Concat(await db.CourseLectures.Select(l => l.TitleAr).ToListAsync())
            .Concat(await db.InstructorProfiles.Select(p => p.BioSummaryAr + p.BioFullAr).ToListAsync())
            .Concat(await db.BlogPosts.Select(p => p.TitleAr + p.ContentHtmlAr).ToListAsync());
        Assert.All(arabic, text => Assert.Equal(text, WesternDigits.Normalize(text)));
    }
}
