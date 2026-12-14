using System.Text.RegularExpressions;
using Madarik.Domain.Common;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Seeding;
using Madarik.Infrastructure.Seeding.Data;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// The Development demo content, seeded into SQLite (real foreign keys, unique indexes and the audit interceptor): twelve
/// published courses whose lessons are YouTube videos played through the privacy-enhanced embed, a credit to the source
/// channel on every course page, a second run that adds nothing, and counters that match the rows behind them.
/// </summary>
public sealed class DemoContentSeedTests
{
    private const string InstructorUserId = "demo-instructor";

    private static async Task<SqliteTestDatabase> SeededDatabaseAsync()
    {
        var database = await SqliteTestDatabase.CreateAsync();
        await using (var context = database.NewContext())
        {
            var accounts = DemoSeedAccounts.Learners.Append(DemoSeedAccounts.Student)
                .Select(a => (a.UserId, a.Email))
                .Append((InstructorUserId, "instructor@madarik.test"));
            foreach (var (id, email) in accounts)
                context.Users.Add(new ApplicationUser { Id = id, UserName = email, Email = email, EmailConfirmed = true, CreatedAtUtc = TestClock.NowUtc });
            await context.SaveChangesAsync();
        }

        await using (var context = database.NewContext())
            await DatabaseSeeder.SeedDemoContentAsync(context, DemoSeedAccounts.All(InstructorUserId), TestClock.NowUtc);
        return database;
    }

    [Fact]
    public async Task Seeding_PublishesTwelveCourses_WithEveryLessonPlayedFromYoutubeNoCookie()
    {
        await using var database = await SeededDatabaseAsync();
        await using var db = database.NewContext();

        var courses = await db.Courses.Include(c => c.Sections).ThenInclude(s => s.Lectures).AsSplitQuery().ToListAsync();
        Assert.Equal(12, courses.Count);
        Assert.All(courses, c =>
        {
            Assert.Equal(CourseStatus.Published, c.Status);
            Assert.InRange(c.Sections.Count, 2, 4);
            Assert.True(VideoEmbedAllowlist.IsAllowed(c.PromoVideoEmbedUrl));
            Assert.Equal(c.Sections.SelectMany(s => s.Lectures).Sum(l => l.DurationSeconds() ?? 0) / 60, c.TotalDurationMinutes);
        });

        var lessons = courses.SelectMany(c => c.Sections).SelectMany(s => s.Lectures).ToList();
        Assert.Equal(118, lessons.Count);
        Assert.All(lessons, l =>
        {
            Assert.StartsWith("https://www.youtube-nocookie.com/embed/", l.VideoEmbedUrl);
            Assert.True(VideoEmbedAllowlist.IsAllowed(l.VideoEmbedUrl));
            Assert.NotNull(l.DurationSeconds());
        });

        var expectedIds = DemoCourses.All.SelectMany(c => c.Sections).SelectMany(s => s.Lessons).Select(l => l.VideoId).ToHashSet();
        Assert.Equal(expectedIds, lessons.Select(l => l.VideoEmbedUrl!["https://www.youtube-nocookie.com/embed/".Length..]).ToHashSet());
        Assert.Equal(12, courses.Count(c => c.Sections.SelectMany(s => s.Lectures).Count(l => l.IsFreePreview) == 1));
    }

    [Fact]
    public async Task Seeding_ASecondTime_AddsNothing()
    {
        await using var database = await SeededDatabaseAsync();
        var before = await CountRowsAsync(database);

        await using (var context = database.NewContext())
            await DatabaseSeeder.SeedDemoContentAsync(context, DemoSeedAccounts.All(InstructorUserId), TestClock.NowUtc.AddDays(1));

        Assert.Equal(before, await CountRowsAsync(database));
    }

    [Fact]
    public async Task EveryCourse_CreditsItsYouTubeChannel_InBothLanguages()
    {
        await using var database = await SeededDatabaseAsync();
        await using var db = database.NewContext();
        var courses = await db.Courses.ToDictionaryAsync(c => c.Slug);

        foreach (var data in DemoCourses.All)
        {
            var course = courses[data.Slug];
            Assert.Contains($"The videos in this course are from the [{data.Source.ChannelNameEn}]({data.Source.ChannelUrl}) channel on YouTube", course.DescriptionEn);
            Assert.Contains($"فيديوهات هذه الدورة من قناة [{data.Source.ChannelNameAr}]({data.Source.ChannelUrl}) على يوتيوب", course.DescriptionAr);
            Assert.Contains(data.Source.PlaylistUrl, course.DescriptionEn);
            Assert.Contains(data.Source.PlaylistUrl, course.DescriptionAr);
            Assert.Contains("is not a Madarik instructor", course.DescriptionEn);
            Assert.Contains("ليس مدرّساً في مَدارِك", course.DescriptionAr);
            Assert.InRange(course.DescriptionEn.Length, 600, 4000);
            Assert.InRange(course.DescriptionAr.Length, 600, 4000);
            // The course hero shows the first 217 characters: the summary paragraph must fill them, not run into a heading.
            Assert.True(data.SummaryEn.Length > 220, data.Slug);
            Assert.True(data.SummaryAr.Length > 220, data.Slug);
        }
    }

    [Fact]
    public async Task Pricing_IsSevenFreeAndFivePaidCourses_PaidEnrolmentsHaveADemoOrder_AndThreeCouponsWork()
    {
        await using var database = await SeededDatabaseAsync();
        await using var db = database.NewContext();

        var courses = await db.Courses.ToListAsync();
        Assert.Equal(7, courses.Count(c => c.Price == 0m));
        Assert.Equal(5, courses.Count(c => c.Price > 0m));
        Assert.InRange(courses.Count(c => c.IsPopular), 4, 6);

        var paidCourseIds = courses.Where(c => c.Price > 0m).Select(c => c.Id).ToHashSet();
        var paidEnrollments = (await db.Enrollments.ToListAsync()).Where(e => paidCourseIds.Contains(e.CourseId)).ToList();
        var orders = await db.Orders.ToListAsync();
        Assert.NotEmpty(paidEnrollments);
        Assert.All(paidEnrollments, e => Assert.Contains(orders, o =>
            o.StudentUserId == e.StudentUserId && o.CourseId == e.CourseId && o.Status == OrderStatus.Paid && o.PaymentReference!.StartsWith("DEMO-", StringComparison.Ordinal)));
        Assert.Equal(paidEnrollments.Count, orders.Count);

        var coupons = await db.Coupons.ToListAsync();
        Assert.Equal(3, coupons.Count);
        Assert.All(coupons, c => Assert.True(c.CanBeRedeemedBy("someone@madarik.test", TestClock.NowUtc)));
    }

    [Fact]
    public async Task CompletedEnrolments_HaveACertificate_AndPassedTheCourseQuiz()
    {
        await using var database = await SeededDatabaseAsync();
        await using var db = database.NewContext();

        var enrollments = await db.Enrollments.ToListAsync();
        var completed = enrollments.Where(e => e.IsCompleted).ToList();
        Assert.True(completed.Count >= 4);
        Assert.Contains(completed, e => e.StudentUserId == DemoSeedAccounts.Student.UserId);
        Assert.All(completed, e => Assert.False(string.IsNullOrWhiteSpace(e.CertificateVerificationCode)));
        Assert.Contains(enrollments, e => e.ProgressPercentage is > 0 and < 100);

        var quizzes = await db.CourseQuizzes.Select(q => new { q.Id, q.CourseSection!.CourseId }).ToListAsync();
        var passed = await db.QuizAttempts.Where(a => a.IsPassed).ToListAsync();
        foreach (var enrollment in completed)
        {
            foreach (var quiz in quizzes.Where(q => q.CourseId == enrollment.CourseId))
                Assert.Contains(passed, a => a.CourseQuizId == quiz.Id && a.StudentUserId == enrollment.StudentUserId);
        }

        Assert.Equal(4, quizzes.Count);
        Assert.True(await db.QuizQuestions.CountAsync() >= 12);
    }

    [Fact]
    public async Task TheOtherPublicSections_AreFilled()
    {
        await using var database = await SeededDatabaseAsync();
        await using var db = database.NewContext();

        Assert.Equal(7, await db.Categories.CountAsync());
        Assert.Equal(5, await db.InstructorProfiles.CountAsync());
        Assert.Equal(12, await db.Courses.CountAsync(c => db.InstructorProfiles.Any(p => p.Id == c.InstructorProfileId)));
        Assert.Equal(3, await db.Courses.CountAsync(c => db.InstructorProfiles.Any(p => p.Id == c.InstructorProfileId && p.ApplicationUserId == InstructorUserId)));
        Assert.Equal(6, await db.BlogPosts.CountAsync());
        Assert.Equal(6, await db.BlogPosts.Select(p => p.PublishedAtUtc).Distinct().CountAsync());
        Assert.True(await db.BlogComments.CountAsync(c => c.IsApproved) >= 3);
        Assert.Equal(4, await db.Testimonials.CountAsync());
        Assert.True(await db.CourseAnnouncements.CountAsync() >= 3);
        Assert.Equal(12, await db.CourseReviews.Select(r => r.CourseId).Distinct().CountAsync());
    }

    [Fact]
    public void DemoAccounts_UseTheReservedTestDomain()
    {
        Assert.All(DemoPeople.Learners, l => Assert.EndsWith("@madarik.test", l.Email, StringComparison.Ordinal));
        Assert.Equal(DemoPeople.Learners.Count, DemoPeople.Learners.Select(l => l.Email).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    /// <summary>
    /// The site vocabulary (UserFacingTextUsesTheSiteVocabularyTests) for the seeded text: the articles are raw string literals,
    /// which that scan reads line by line and cannot see whole.
    /// </summary>
    [Fact]
    public async Task SeededText_UsesTheSiteVocabulary()
    {
        await using var database = await SeededDatabaseAsync();
        await using var db = database.NewContext();
        var banned = new Regex(@"\b(lectures?|tracks?|term|semesters?|admissions?|cohorts?|faculty|tuition|capstones?)\b|مسار|محاضر", RegexOptions.IgnoreCase);

        var texts = (await db.Courses.Select(c => c.TitleEn + " " + c.TitleAr + " " + c.DescriptionEn + " " + c.DescriptionAr + " " + c.CapstoneBriefEn + " " + c.CapstoneBriefAr).ToListAsync())
            .Concat(await db.CourseSections.Select(s => s.TitleEn + " " + s.TitleAr).ToListAsync())
            .Concat(await db.CourseLectures.Select(l => l.TitleEn + " " + l.TitleAr).ToListAsync())
            .Concat(await db.BlogPosts.Select(p => p.TitleEn + p.TitleAr + p.ExcerptEn + p.ExcerptAr + p.ContentHtmlEn + p.ContentHtmlAr).ToListAsync())
            .Concat(await db.InstructorProfiles.Select(p => p.TitleEn + p.TitleAr + p.BioFullEn + p.BioFullAr).ToListAsync())
            .Concat(await db.CourseReviews.Select(r => r.Comment).ToListAsync())
            .Concat(await db.Testimonials.Select(t => t.QuoteEn + t.QuoteAr).ToListAsync())
            .Concat(await db.CourseAnnouncements.Select(a => a.Title + a.Content).ToListAsync());

        Assert.All(texts, text => Assert.DoesNotMatch(banned, text));
    }

    private static async Task<string> CountRowsAsync(SqliteTestDatabase database)
    {
        await using var db = database.NewContext();
        int[] counts =
        [
            await db.Categories.CountAsync(), await db.InstructorProfiles.CountAsync(), await db.Courses.CountAsync(),
            await db.CourseSections.CountAsync(), await db.CourseLectures.CountAsync(), await db.CourseQuizzes.CountAsync(),
            await db.QuizQuestions.CountAsync(), await db.QuizAttempts.CountAsync(), await db.CourseAnnouncements.CountAsync(),
            await db.Enrollments.CountAsync(), await db.LectureCompletions.CountAsync(), await db.Orders.CountAsync(),
            await db.CourseReviews.CountAsync(), await db.BlogPosts.CountAsync(), await db.BlogComments.CountAsync(),
            await db.Testimonials.CountAsync(), await db.Coupons.CountAsync()
        ];
        return string.Join(",", counts);
    }
}
