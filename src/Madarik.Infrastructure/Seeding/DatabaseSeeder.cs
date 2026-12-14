using System.Globalization;
using System.Text;
using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Seeding.Data;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Infrastructure.Seeding;

/// <summary>A demo account the seeder may enrol: the configured demo student or one of the demo learners.</summary>
public sealed record DemoAccount(string UserId, string Email, string NameEn, string NameAr);

/// <param name="InstructorUserId">The configured demo instructor account, if any (it gets <see cref="DemoPeople.AccountInstructorKey"/>).</param>
/// <param name="Student">The configured demo student, if any.</param>
/// <param name="Learners">The demo learner accounts that exist (matched to <see cref="DemoPeople.Learners"/> by email).</param>
public sealed record DemoAccounts(string? InstructorUserId, DemoAccount? Student, IReadOnlyList<DemoAccount> Learners)
{
    public static readonly DemoAccounts None = new(null, null, []);
}

/// <summary>
/// The Development demo content (IdentitySeeder calls it only in Development with Seed:DemoData=true): categories, five
/// instructors, twelve published courses built from YouTube playlists, quizzes, announcements, enrolments with progress,
/// demo orders, reviews, testimonials, journal articles and coupons. Everything is added in one SaveChanges, so a failed
/// run leaves nothing half-seeded; the first course's link marks the content as seeded, so a second run adds nothing.
/// </summary>
public static class DatabaseSeeder
{
    public static async Task SeedDemoContentAsync(AppDbContext context, DemoAccounts accounts, DateTime nowUtc, CancellationToken ct = default)
    {
        var marker = DemoCourses.All[0].Slug;
        if (await context.Courses.IgnoreQueryFilters().AnyAsync(c => c.Slug == marker, ct))
        {
            await GiveDemoProfileToInstructorAsync(context, accounts.InstructorUserId, ct);
            return;
        }

        var categories = await CategoriesAsync(context, ct);
        var instructors = await InstructorsAsync(context, accounts.InstructorUserId, ct);
        var courses = AddCourses(context, categories, instructors);
        AddEnrollmentsAndReviews(context, courses, instructors, accounts, nowUtc);
        AddArticles(context, categories, instructors, accounts, nowUtc);
        await AddTestimonialsAsync(context, ct);
        await AddCouponsAsync(context, nowUtc, ct);

        await context.SaveChangesAsync(ct);
    }

    private sealed record SeededCourse(DemoCourse Data, Course Course, IReadOnlyList<CourseLecture> Lessons, CourseQuiz? Quiz);

    /// <summary>Reuses a category that already has the slug (an admin may have made it), otherwise adds it.</summary>
    private static async Task<Dictionary<string, Category>> CategoriesAsync(AppDbContext context, CancellationToken ct)
    {
        (string Slug, string NameEn, string NameAr)[] wanted =
        [
            ("web-fundamentals", "Web Fundamentals", "أساسيات الويب"),
            ("frontend-development", "Front-end Development", "تطوير الواجهات الأمامية"),
            ("backend-development", "Back-end Development", "تطوير الخوادم"),
            ("programming-fundamentals", "Programming Fundamentals", "أساسيات البرمجة"),
            ("databases", "Databases", "قواعد البيانات"),
            ("developer-tools", "Developer Tools", "أدوات المطوّر"),
            ("algorithms-data-structures", "Algorithms and Data Structures", "الخوارزميات وهياكل البيانات")
        ];

        var slugs = wanted.Select(w => w.Slug).ToList();
        var existing = await context.Categories.Where(c => slugs.Contains(c.Slug)).ToDictionaryAsync(c => c.Slug, ct);
        foreach (var (slug, nameEn, nameAr) in wanted.Where(w => !existing.ContainsKey(w.Slug)))
        {
            var category = new Category(nameEn, nameAr, slug);
            context.Categories.Add(category);
            existing[slug] = category;
        }

        return existing;
    }

    /// <summary>The demo instructor account gets its profile unless it already has one (one profile per account).</summary>
    private static async Task<Dictionary<string, InstructorProfile>> InstructorsAsync(
        AppDbContext context, string? instructorUserId, CancellationToken ct)
    {
        var accountIsFree = !string.IsNullOrWhiteSpace(instructorUserId) &&
                            !await context.InstructorProfiles.AnyAsync(p => p.ApplicationUserId == instructorUserId, ct);

        var profiles = new Dictionary<string, InstructorProfile>();
        foreach (var i in DemoPeople.Instructors)
        {
            var owner = accountIsFree && i.Key == DemoPeople.AccountInstructorKey ? instructorUserId : null;
            var profile = new InstructorProfile(i.NameEn, i.NameAr, i.TitleEn, i.TitleAr, i.SummaryEn, i.SummaryAr, i.BioEn, i.BioAr,
                photoUrl: null, owner);
            context.InstructorProfiles.Add(profile);
            profiles[i.Key] = profile;
        }

        return profiles;
    }

    private static Dictionary<string, SeededCourse> AddCourses(
        AppDbContext context, Dictionary<string, Category> categories, Dictionary<string, InstructorProfile> instructors)
    {
        var seeded = new Dictionary<string, SeededCourse>();
        foreach (var data in DemoCourses.All)
        {
            var instructor = instructors[data.InstructorKey];
            var firstVideo = data.Sections[0].Lessons[0].VideoId;
            var course = new Course(
                data.TitleEn, data.TitleAr, data.Slug,
                DescriptionEn(data, instructor), DescriptionAr(data, instructor),
                data.Price, data.ThumbnailUrl, YoutubeLink(firstVideo),
                categories[data.CategorySlug].Id, instructor.Id,
                data.IsPopular, enrolledStudentsCount: 0, totalDurationMinutes: LessonMinutes(data), status: CourseStatus.Published);
            course.SetLearningRules(data.SequentialLessons, data.FinalProjectEn is not null, data.FinalProjectEn, data.FinalProjectAr);
            context.Courses.Add(course);

            var lessons = new List<CourseLecture>();
            CourseSection? lastSection = null;
            for (var s = 0; s < data.Sections.Count; s++)
            {
                var sectionData = data.Sections[s];
                var section = new CourseSection(course.Id, sectionData.TitleEn, sectionData.TitleAr, s + 1);
                context.CourseSections.Add(section);
                lastSection = section;

                for (var l = 0; l < sectionData.Lessons.Count; l++)
                {
                    var lessonData = sectionData.Lessons[l];
                    // The first lesson of the course is an open preview on the course page.
                    var lesson = new CourseLecture(section.Id, WesternDigits.Normalize(lessonData.TitleEn), WesternDigits.Normalize(lessonData.TitleAr),
                        Duration(lessonData.Seconds), l + 1, isFreePreview: lessons.Count == 0);
                    lesson.UpdateVideoUrl(YoutubeLink(lessonData.VideoId));
                    context.CourseLectures.Add(lesson);
                    lessons.Add(lesson);
                }
            }

            CourseQuiz? quiz = null;
            if (data.Quiz is not null && lastSection is not null)
            {
                quiz = new CourseQuiz(lastSection.Id, data.Quiz.TitleEn, data.Quiz.TitleAr);
                context.CourseQuizzes.Add(quiz);
                for (var q = 0; q < data.Quiz.Questions.Count; q++)
                {
                    var question = data.Quiz.Questions[q];
                    context.QuizQuestions.Add(new QuizQuestion(quiz.Id, question.TextEn, question.TextAr,
                        question.A, question.B, question.C, question.D, question.Correct, q + 1));
                }
            }

            if (data.Announcement is not null)
                context.CourseAnnouncements.Add(new CourseAnnouncement(course.Id, data.Announcement.Title, data.Announcement.Content, data.Announcement.IsPinned));

            seeded[data.Slug] = new SeededCourse(data, course, lessons, quiz);
        }

        return seeded;
    }

    /// <summary>
    /// Enrolments with lessons completed in order (a learner who finished every lesson of a course with a quiz also passed
    /// it, so the course is completed with a certificate), a paid demo order for each paid course, and the reviews. The
    /// stored counters (students, reviews, instructor rating) match the rows, as the pages show both.
    /// </summary>
    private static void AddEnrollmentsAndReviews(
        AppDbContext context, Dictionary<string, SeededCourse> courses, Dictionary<string, InstructorProfile> instructors,
        DemoAccounts accounts, DateTime nowUtc)
    {
        var plans = new List<(DemoAccount Account, DemoEnrollment Plan)>();
        if (accounts.Student is not null)
            plans.AddRange(DemoPeople.StudentEnrollments.Select(e => (accounts.Student, e)));
        foreach (var learner in DemoPeople.Learners)
        {
            var account = accounts.Learners.FirstOrDefault(a => string.Equals(a.Email, learner.Email, StringComparison.OrdinalIgnoreCase));
            if (account is not null)
                plans.AddRange(learner.Enrollments.Select(e => (account, e)));
        }

        var reviewsPerCourse = new Dictionary<Guid, List<int>>();
        foreach (var (account, plan) in plans)
        {
            var seeded = courses[plan.CourseSlug];
            var course = seeded.Course;
            var enrolledAt = nowUtc.AddDays(-plan.DaysAgo);

            var enrollment = new Enrollment(account.UserId, course.Id, account.NameEn, account.NameAr);
            enrollment.StampCreated(enrolledAt);
            context.Enrollments.Add(enrollment);
            course.IncrementEnrollment();

            if (course.Price > 0m)
            {
                var order = new Order(account.UserId, course.Id, course.Price, account.Email);
                // The checkout's reference format: DEMO- and twelve characters (the random end of a UUID v7).
                order.MarkAsPaid("DEMO-" + Guid.CreateVersion7().ToString("N")[^12..].ToUpperInvariant(), enrolledAt);
                context.Orders.Add(order);
            }

            var lessonData = seeded.Data.Sections.SelectMany(s => s.Lessons).ToList();
            var done = Math.Clamp(plan.LessonsDone, 0, seeded.Lessons.Count);
            for (var i = 0; i < done; i++)
            {
                var completion = new LectureCompletion(enrollment.Id, seeded.Lessons[i].Id, lessonData[i].Seconds);
                completion.StampCreated(enrolledAt.AddDays(Math.Min(i, plan.DaysAgo)));
                context.LectureCompletions.Add(completion);
            }

            var finishedLessons = done == seeded.Lessons.Count;
            if (finishedLessons && seeded.Quiz is not null)
                context.QuizAttempts.Add(new QuizAttempt(seeded.Quiz.Id, account.UserId, 100, isPassed: true, enrolledAt.AddDays(done)));

            enrollment.RecalculateProgress(seeded.Lessons.Count, done, enrolledAt.AddDays(Math.Min(done, plan.DaysAgo)));
            if (!finishedLessons)
                enrollment.UpdateWatchPosition(seeded.Lessons[done].Id, 95);

            if (plan.Review is { } review)
            {
                var name = review.InEnglish ? account.NameEn : account.NameAr;
                context.CourseReviews.Add(new CourseReview(course.Id, name, reviewerAvatarUrl: null, review.Comment, review.Rating, account.UserId));
                if (!reviewsPerCourse.TryGetValue(course.Id, out var ratings))
                    reviewsPerCourse[course.Id] = ratings = [];
                ratings.Add(review.Rating);
            }
        }

        foreach (var seeded in courses.Values)
            seeded.Course.SetReviewsCount(reviewsPerCourse.GetValueOrDefault(seeded.Course.Id)?.Count ?? 0);

        foreach (var (key, profile) in instructors)
        {
            var ratings = courses.Values
                .Where(c => c.Data.InstructorKey == key)
                .SelectMany(c => reviewsPerCourse.GetValueOrDefault(c.Course.Id) ?? [])
                .ToList();
            if (ratings.Count > 0)
                profile.UpdateAverageRating((decimal)ratings.Average());
        }
    }

    private static void AddArticles(
        AppDbContext context, Dictionary<string, Category> categories, Dictionary<string, InstructorProfile> instructors,
        DemoAccounts accounts, DateTime nowUtc)
    {
        foreach (var data in DemoBlogPosts.All)
        {
            var author = instructors[data.AuthorKey];
            var post = new BlogPost(data.TitleEn, data.TitleAr, data.Slug, data.ExcerptEn, data.ExcerptAr,
                data.ContentHtmlEn, data.ContentHtmlAr, data.CoverImageUrl, categories[data.CategorySlug].Id,
                author.FullNameEn, author.FullNameAr);
            post.StampCreated(nowUtc.AddDays(-data.DaysAgo));
            context.BlogPosts.Add(post);

            foreach (var comment in data.Comments)
            {
                var learner = DemoPeople.Learners.FirstOrDefault(l => l.Email == comment.LearnerEmail);
                if (learner is null || !accounts.Learners.Any(a => string.Equals(a.Email, learner.Email, StringComparison.OrdinalIgnoreCase)))
                    continue;
                context.BlogComments.Add(new BlogComment(post.Id, comment.InEnglish ? learner.NameEn : learner.NameAr, learner.Email,
                    comment.Message, isApproved: true));
            }
        }
    }

    /// <summary>The home page shows the first four; an admin's own testimonials are left alone.</summary>
    private static async Task AddTestimonialsAsync(AppDbContext context, CancellationToken ct)
    {
        if (await context.Testimonials.AnyAsync(ct))
            return;

        var order = 1;
        foreach (var t in DemoPeople.Testimonials)
            context.Testimonials.Add(new Testimonial(t.NameEn, t.NameAr, t.QuoteEn, t.QuoteAr, avatarUrl: null, order++));
    }

    private static async Task AddCouponsAsync(AppDbContext context, DateTime nowUtc, CancellationToken ct)
    {
        var codes = DemoPeople.Coupons.Select(c => c.Code).ToList();
        var existing = await context.Coupons.IgnoreQueryFilters().Where(c => codes.Contains(c.Code)).Select(c => c.Code).ToListAsync(ct);
        foreach (var coupon in DemoPeople.Coupons.Where(c => !existing.Contains(c.Code)))
            context.Coupons.Add(new CouponCode(coupon.Code, coupon.DiscountPercentage, nowUtc.AddDays(coupon.ValidForDays), maxUses: coupon.MaxUses));
    }

    /// <summary>
    /// The demo content was seeded before this demo instructor account existed (or with another one): the account gets the
    /// demo profile that has no account yet, so it owns the same courses as after a fresh seed. Nothing changes when the
    /// account already has a profile or the demo profile belongs to someone.
    /// </summary>
    private static async Task GiveDemoProfileToInstructorAsync(AppDbContext context, string? instructorUserId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(instructorUserId) ||
            await context.InstructorProfiles.AnyAsync(p => p.ApplicationUserId == instructorUserId, ct))
            return;

        var nameEn = DemoPeople.Instructors.Single(i => i.Key == DemoPeople.AccountInstructorKey).NameEn;
        var demoProfile = await context.InstructorProfiles
            .FirstOrDefaultAsync(p => p.FullNameEn == nameEn && p.ApplicationUserId == null, ct);
        if (demoProfile is null)
            return;

        demoProfile.AssignToAccount(instructorUserId);
        await context.SaveChangesAsync(ct);
    }

    private static string YoutubeLink(string videoId) => $"https://www.youtube.com/watch?v={videoId}";

    /// <summary>"m:ss" or "h:mm:ss", the format the lesson form uses.</summary>
    /// <summary>"m:ss" (minutes may pass 59), the format the lesson form accepts.</summary>
    private static string Duration(int seconds) => string.Create(CultureInfo.InvariantCulture, $"{seconds / 60}:{seconds % 60:00}");

    /// <summary>The course description (simple Markdown, rendered by RichText): summary, what you learn, requirements, level, video source.</summary>
    internal static string DescriptionEn(DemoCourse c, InstructorProfile instructor)
    {
        var level = c.Level switch
        {
            DemoLevel.Beginner => "Beginner",
            DemoLevel.Intermediate => "Intermediate",
            _ => "Advanced"
        };
        var text = new StringBuilder()
            .AppendLine(c.SummaryEn).AppendLine()
            .AppendLine("## What you will learn");
        foreach (var item in c.LearnEn)
            text.Append("- ").AppendLine(item);
        text.AppendLine().AppendLine("## Requirements");
        foreach (var item in c.RequirementsEn)
            text.Append("- ").AppendLine(item);
        text.AppendLine().AppendLine("## Level")
            .AppendLine(c.LevelNoteEn is null ? $"{level}." : $"{level}. {c.LevelNoteEn}")
            .AppendLine().AppendLine("## Where the videos come from")
            .Append(CultureInfo.InvariantCulture,
                $"The videos in this course are from the [{c.Source.ChannelNameEn}]({c.Source.ChannelUrl}) channel on YouTube ")
            .Append(CultureInfo.InvariantCulture, $"([original playlist]({c.Source.PlaylistUrl})), and all rights to them stay with the channel. ")
            .Append(CultureInfo.InvariantCulture, $"{instructor.FullNameEn} chose the lessons and arranged them into sections for Madarik. ")
            .Append("The channel's author is not a Madarik instructor and is not connected with Madarik.");
        return text.ToString();
    }

    /// <summary>The course length by the same rule as every lesson change (<see cref="Course.MinutesFromLessons"/>).</summary>
    internal static int LessonMinutes(DemoCourse c)
        => Course.MinutesFromLessons(c.Sections.SelectMany(s => s.Lessons).Select(l => Duration(l.Seconds)));

    private static string DescriptionAr(DemoCourse c, InstructorProfile instructor)
    {
        var level = c.Level switch
        {
            DemoLevel.Beginner => "مبتدئ",
            DemoLevel.Intermediate => "متوسط",
            _ => "متقدم"
        };
        var text = new StringBuilder()
            .AppendLine(c.SummaryAr).AppendLine()
            .AppendLine("## ما ستتعلمه");
        foreach (var item in c.LearnAr)
            text.Append("- ").AppendLine(item);
        text.AppendLine().AppendLine("## المتطلبات");
        foreach (var item in c.RequirementsAr)
            text.Append("- ").AppendLine(item);
        text.AppendLine().AppendLine("## المستوى")
            .AppendLine(c.LevelNoteAr is null ? $"{level}." : $"{level}. {c.LevelNoteAr}")
            .AppendLine().AppendLine("## مصدر الفيديوهات")
            .Append(CultureInfo.InvariantCulture,
                $"فيديوهات هذه الدورة من قناة [{c.Source.ChannelNameAr}]({c.Source.ChannelUrl}) على يوتيوب ")
            .Append(CultureInfo.InvariantCulture, $"([قائمة التشغيل الأصلية]({c.Source.PlaylistUrl}))، وحقوقها محفوظة لأصحاب القناة. ")
            .Append(CultureInfo.InvariantCulture, $"اختار {instructor.FullNameAr} الدروس ورتّبها في أقسام لمَدارِك، ")
            .Append("وصاحب القناة ليس مدرّساً في مَدارِك ولا صلة له بها.");
        return text.ToString();
    }
}
