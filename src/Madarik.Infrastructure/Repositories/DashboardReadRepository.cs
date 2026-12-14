using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Paging;
using Madarik.Application.Features.Courses.DTOs;
using Madarik.Application.Features.Dashboards.DTOs;
using Madarik.Application.Features.Instructors.DTOs;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;

namespace Madarik.Infrastructure.Repositories;

public sealed class DashboardReadRepository(
    AppDbContext dbContext,
    HybridCache hybridCache,
    TimeProvider clock) : IDashboardReadRepository
{
    private static readonly HybridCacheEntryOptions AdminStatsCacheOptions = new()
    {
        Expiration = TimeSpan.FromSeconds(60),
        LocalCacheExpiration = TimeSpan.FromSeconds(60)
    };

    public async Task<AdminDashboardDto> GetAdminDashboardAsync(CancellationToken ct = default)
    {
        var stats = await AdminStatsAsync(ct);
        var recentCourses = await RecentCoursesAsync(ct);
        var allInstructors = await GetInstructorOptionsAsync(ct);
        var allCategories = await GetAdminCategoriesAsync(ct);
        var recentMessages = await RecentMessagesAsync(ct);

        var trend = await hybridCache.GetOrCreateAsync(
            "admin:dashboard:enrollment-trend:v1",
            async cancel => await EnrollmentTrendAsync(dbContext.Enrollments.AsNoTracking(), cancel),
            AdminStatsCacheOptions,
            tags: ["admin-stats"],
            cancellationToken: ct);

        return new AdminDashboardDto(
            stats.TotalCourses,
            stats.TotalInstructors,
            stats.TotalStudents,
            stats.TotalDemoRevenue,
            stats.UnreadMessagesCount,
            stats.PendingReviewCourses,
            stats.PendingOutboxCount,
            recentCourses,
            allInstructors,
            allCategories,
            recentMessages)
        {
            EnrollmentTrend = trend,
            // Not cached: a decision must leave the count at once.
            PendingProfileChangesCount = await dbContext.InstructorProfileChangeRequests
                .AsNoTracking()
                .CountAsync(r => r.Status == ProfileChangeStatus.Pending && r.InstructorProfile != null, ct)
        };
    }

    /// <summary>The COUNT and SUM figures of the admin dashboard, cached for 60 seconds under the tag "admin-stats".</summary>
    private async Task<AdminStatsSnapshotDto> AdminStatsAsync(CancellationToken ct)
        => await hybridCache.GetOrCreateAsync(
            "admin:dashboard:stats:v4",
            async cancel =>
            {
                var totalCourses = await dbContext.Courses.AsNoTracking().CountAsync(cancel);
                var totalInstructors = await dbContext.InstructorProfiles.AsNoTracking().CountAsync(cancel);
                // Students, not enrollments: one student in three courses is one student (the label says "Students").
                var totalStudents = await dbContext.Enrollments.AsNoTracking().Select(e => e.StudentUserId).Distinct().CountAsync(cancel);

                var totalDemoRevenue = await dbContext.Orders
                    .AsNoTracking()
                    .Where(o => o.Status == OrderStatus.Paid)
                    .SumAsync(o => (decimal?)o.Amount, cancel) ?? 0m;

                var unreadMessagesCount = await dbContext.ContactMessages
                    .AsNoTracking()
                    .CountAsync(m => !m.IsRead, cancel);

                var pendingReviewCourses = await dbContext.Courses
                    .AsNoTracking()
                    .CountAsync(c => c.Status == CourseStatus.PendingReview, cancel);

                var pendingOutboxCount = await dbContext.OutboxMessages
                    .AsNoTracking()
                    .CountAsync(o => o.ProcessedOnUtc == null && !o.IsDeadLetter, cancel);

                return new AdminStatsSnapshotDto(
                    totalCourses,
                    totalInstructors,
                    totalStudents,
                    totalDemoRevenue,
                    unreadMessagesCount,
                    pendingReviewCourses,
                    pendingOutboxCount);
            },
            AdminStatsCacheOptions,
            tags: ["admin-stats"],
            cancellationToken: ct);

    /// <summary>Only the latest 8 courses for the table; all the counts come from the statistics, not from this list.</summary>
    private async Task<List<CourseWithCurriculumDto>> RecentCoursesAsync(CancellationToken ct)
    {
        var recentCoursesEntities = await dbContext.Courses
            .AsNoTracking()
            .AsSplitQuery()
            .Include(c => c.Category)
            .Include(c => c.InstructorProfile)
            .Include(c => c.Sections)
                .ThenInclude(s => s.Lectures)
            .OrderByDescending(c => c.CreatedAtUtc)
            .Take(8)
            .ToListAsync(ct);

        return recentCoursesEntities.Select(MapToCourseWithCurriculum).ToList();
    }

    /// <summary>The dashboard shows the latest five; the inbox page has them all.</summary>
    private async Task<List<ContactMessageItemDto>> RecentMessagesAsync(CancellationToken ct)
        => await dbContext.ContactMessages
            .AsNoTracking()
            .OrderByDescending(m => m.CreatedAtUtc)
            .Take(5)
            .Select(m => new ContactMessageItemDto(m.Id, m.FullName, m.Phone, m.Email, m.Subject, m.Message, m.IsRead, m.CreatedAtUtc))
            .ToListAsync(ct);

    /// <summary>
    /// Grouping by day in the database (one row per day that has enrolments, 30 rows at most), then the empty days are filled with zero.
    /// </summary>
    private async Task<List<DailyCountDto>> EnrollmentTrendAsync(IQueryable<Enrollment> enrollments, CancellationToken ct)
    {
        var lastDay = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var from = lastDay.AddDays(1 - EnrollmentTrend.Days).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

        var rows = await enrollments
            .Where(e => e.EnrolledAtUtc >= from)
            .GroupBy(e => e.EnrolledAtUtc.Date)
            .Select(g => new { Day = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        return [.. EnrollmentTrend.Fill(lastDay, EnrollmentTrend.Days,
            rows.ToDictionary(r => DateOnly.FromDateTime(r.Day), r => r.Count))];
    }

    public async Task<InstructorDashboardDto> GetInstructorDashboardAsync(string applicationUserId, CancellationToken ct = default)
    {
        var instructor = await dbContext.InstructorProfiles
            .AsNoTracking()
            .FirstOrDefaultAsync(i => i.ApplicationUserId == applicationUserId, ct);
        // Security note: there used to be a fallback to the first instructor in the table, so any instructor without a profile saw the courses and revenue of another instructor

        // Categories are shared, not owned: an account without a profile (an admin with the Instructor role) still gets
        // them, or the course form showed an empty Category list.
        var categories = await CategoryOptionsAsync(ct);

        if (instructor is null)
        {
            return new InstructorDashboardDto(
                // No profile yet: no invented title, only the role name.
                Guid.Empty, "Instructor", "مدرّس", string.Empty, string.Empty, 0m, 0, 0, 0m,
                Array.Empty<CourseWithCurriculumDto>(), categories);
        }

        var myCourses = await InstructorCoursesAsync(instructor.Id, ct);
        var averageRating = await InstructorAverageRatingAsync(instructor.Id, ct);

        var instructorDemoRevenue = await dbContext.Orders
            .AsNoTracking()
            .Where(o => o.Status == OrderStatus.Paid && o.Course != null && o.Course.InstructorProfileId == instructor.Id)
            .SumAsync(o => (decimal?)o.Amount, ct) ?? 0m;

        // The same measure as the "الطلاب" column of the course table under it (each course's student counter), so the
        // summary is the sum of the rows the instructor sees; the chart beside it is the last 30 days of enrolments.
        var totalInstructorStudents = myCourses.Sum(c => c.EnrolledStudentsCount);

        var totalInstructorCourses = await dbContext.Courses
            .AsNoTracking()
            .CountAsync(c => c.InstructorProfileId == instructor.Id, ct);

        return new InstructorDashboardDto(
            instructor.Id,
            instructor.FullNameEn,
            instructor.FullNameAr,
            instructor.TitleEn,
            instructor.TitleAr,
            averageRating,
            totalInstructorCourses,
            totalInstructorStudents,
            instructorDemoRevenue,
            myCourses,
            categories)
        {
            EnrollmentTrend = await EnrollmentTrendAsync(
                dbContext.Enrollments.AsNoTracking().Where(e => e.Course != null && e.Course.InstructorProfileId == instructor.Id), ct)
        };
    }

    // The same rules as the submissions page and the question inbox's default filter, so each count matches the list
    // its link opens.
    public async Task<InstructorAttentionCountsDto> GetInstructorAttentionCountsAsync(Guid instructorProfileId, CancellationToken ct = default)
    {
        var pendingSubmissions = await dbContext.ProjectSubmissions
            .AsNoTracking()
            .CountAsync(p => p.Status == SubmissionStatus.PendingReview
                && p.Enrollment != null && p.Enrollment.Course != null
                && p.Enrollment.Course.InstructorProfileId == instructorProfileId, ct);

        var unresolvedQuestions = await dbContext.LectureQuestions
            .AsNoTracking()
            .CountAsync(q => !q.IsResolved && !q.IsHidden
                && q.CourseLecture != null && q.CourseLecture.CourseSection != null
                && q.CourseLecture.CourseSection.Course != null
                && q.CourseLecture.CourseSection.Course.InstructorProfileId == instructorProfileId, ct);

        return new InstructorAttentionCountsDto(pendingSubmissions, unresolvedQuestions);
    }

    private async Task<List<CategoryHierarchyDto>> CategoryOptionsAsync(CancellationToken ct)
        => await dbContext.Categories
            .AsNoTracking()
            .OrderBy(cat => cat.NameEn)
            .Select(cat => new CategoryHierarchyDto(cat.Id, cat.NameEn, cat.NameAr, cat.Slug, cat.Courses.Count, Array.Empty<CategoryHierarchyDto>()))
            .ToListAsync(ct);

    /// <summary>
    /// Every course of the instructor with its section and lesson counts. No cap: the curriculum, analytics and
    /// announcements pickers use this list, and Take(20) left an instructor's 21st course unreachable there. No
    /// curriculum either: every instructor page calls this, and the counts are all the lists show
    /// (GetInstructorCourseCurriculumAsync loads the one course the curriculum page edits).
    /// </summary>
    private async Task<List<CourseWithCurriculumDto>> InstructorCoursesAsync(Guid instructorId, CancellationToken ct)
    {
        var courseEntities = await dbContext.Courses
            .AsNoTracking()
            .Include(c => c.Category)
            .Include(c => c.InstructorProfile)
            .Where(c => c.InstructorProfileId == instructorId)
            .OrderByDescending(c => c.CreatedAtUtc).ThenBy(c => c.Id)
            .ToListAsync(ct);

        var counts = await dbContext.CourseSections
            .AsNoTracking()
            .Where(s => s.Course != null && s.Course.InstructorProfileId == instructorId)
            .GroupBy(s => s.CourseId)
            .Select(g => new { CourseId = g.Key, Sections = g.Count(), Lessons = g.Sum(s => s.Lectures.Count) })
            .ToDictionaryAsync(x => x.CourseId, ct);

        return courseEntities
            .Select(c => MapToCourseWithCurriculum(c) with
            {
                TotalSectionsCount = counts.TryGetValue(c.Id, out var n) ? n.Sections : 0,
                TotalLecturesCount = counts.TryGetValue(c.Id, out var m) ? m.Lessons : 0
            })
            .ToList();
    }

    private async Task<decimal> InstructorAverageRatingAsync(Guid instructorId, CancellationToken ct)
    {
        var computedRating = await dbContext.CourseReviews
            .AsNoTracking()
            .Where(r => r.Course != null && r.Course.InstructorProfileId == instructorId)
            .Select(r => (double?)r.Rating)
            .AverageAsync(ct);

        return computedRating.HasValue
            ? Math.Round((decimal)computedRating.Value, 2)
            : 0m;
    }

    public async Task<StudentDashboardDto> GetStudentDashboardAsync(string studentUserId, CancellationToken ct = default)
    {
        var user = await dbContext.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == studentUserId, ct);
        // The greeting follows the page language: both names go to the page (it used to be English only).
        var studentNameEn = string.IsNullOrWhiteSpace(user?.FullNameEn) ? "Student" : user.FullNameEn;
        var studentNameAr = string.IsNullOrWhiteSpace(user?.FullNameAr) ? studentNameEn : user.FullNameAr;

        var enrollments = await dbContext.Enrollments
            .AsNoTracking()
            .Where(e => e.StudentUserId == studentUserId)
            .OrderByDescending(e => e.EnrolledAtUtc)
            .Select(e => new StudentEnrollmentItemDto(
                e.Id, e.CourseId, e.StudentDisplayNameEn, e.StudentDisplayNameAr,
                e.Course != null ? e.Course.TitleEn : "",
                e.Course != null ? e.Course.TitleAr : "",
                e.Course != null ? e.Course.Slug : "",
                e.Course != null ? e.Course.ThumbnailUrl : "",
                e.Course != null && e.Course.InstructorProfile != null ? e.Course.InstructorProfile.FullNameEn : "Instructor",
                e.Course != null && e.Course.InstructorProfile != null ? e.Course.InstructorProfile.FullNameAr : "المدرّس",
                e.ProgressPercentage, e.IsCompleted, e.EnrolledAtUtc, e.CertificateVerificationCode ?? string.Empty))
            .ToListAsync(ct);

        var enrolledIds = enrollments.Select(e => e.CourseId).ToList();
        enrollments = await WithNextLessonsAsync(enrollments, ct);

        var recommended = await dbContext.Courses
            .AsNoTracking()
            .Where(c => !enrolledIds.Contains(c.Id) && c.Status == CourseStatus.Published)
            .OrderByDescending(c => c.EnrolledStudentsCount)
            .Take(4)
            .Select(c => new CourseCardDto(
                c.Id,
                c.TitleEn,
                c.TitleAr,
                c.Slug,
                c.Price,
                c.ThumbnailUrl,
                c.EnrolledStudentsCount,
                c.ReviewsCount,
                c.TotalDurationMinutes,
                c.Category != null ? c.Category.NameEn : "General",
                c.Category != null ? c.Category.NameAr : "عام",
                c.InstructorProfile != null ? c.InstructorProfile.FullNameEn : "Instructor",
                c.InstructorProfile != null ? c.InstructorProfile.FullNameAr : "المدرّس",
                c.InstructorProfile != null ? c.InstructorProfile.PhotoUrl : null)
            { SlugAr = c.SlugAr })
            .ToListAsync(ct);

        return new StudentDashboardDto(
            studentUserId, studentNameEn, studentNameAr,
            enrollments.Count,
            enrollments.Count(e => e.IsCompleted),
            enrollments.Count(e => !e.IsCompleted),
            enrollments, recommended);
    }

    /// <summary>
    /// Each unfinished course's first lesson not yet completed, in the classroom's syllabus order (section, then lesson
    /// order, then id), so the dashboard names the lesson the classroom will open. Two flat queries and a pick in memory:
    /// a "first lesson per course" subquery needs SQL APPLY, which SQLite lacks.
    /// </summary>
    private async Task<List<StudentEnrollmentItemDto>> WithNextLessonsAsync(
        List<StudentEnrollmentItemDto> enrollments, CancellationToken ct)
    {
        var open = enrollments.Where(e => !e.IsCompleted).ToList();
        if (open.Count == 0)
            return enrollments;
        var openEnrollmentIds = open.Select(e => e.EnrollmentId).ToList();
        // Finished courses need no next lesson, so their syllabi are not read.
        var openCourseIds = open.Select(e => e.CourseId).Distinct().ToList();

        var lessons = await dbContext.CourseLectures
            .AsNoTracking()
            .Where(l => l.CourseSection != null && openCourseIds.Contains(l.CourseSection.CourseId))
            .Select(l => new
            {
                l.Id,
                l.CourseSection!.CourseId,
                SectionOrder = l.CourseSection.DisplayOrder,
                SectionId = l.CourseSectionId,
                l.DisplayOrder,
                l.TitleEn,
                l.TitleAr
            })
            .ToListAsync(ct);

        var completed = (await dbContext.LectureCompletions
                .AsNoTracking()
                .Where(lc => openEnrollmentIds.Contains(lc.EnrollmentId))
                .Select(lc => new { lc.EnrollmentId, lc.CourseLectureId })
                .ToListAsync(ct))
            .ToLookup(lc => lc.EnrollmentId, lc => lc.CourseLectureId);

        var syllabusByCourse = lessons
            .OrderBy(l => l.SectionOrder).ThenBy(l => l.SectionId)
            .ThenBy(l => l.DisplayOrder).ThenBy(l => l.Id)
            .ToLookup(l => l.CourseId);

        return enrollments.Select(e =>
        {
            if (e.IsCompleted)
                return e;
            var done = completed[e.EnrollmentId].ToHashSet();
            var next = syllabusByCourse[e.CourseId].FirstOrDefault(l => !done.Contains(l.Id));
            return next is null ? e : e with { NextLessonId = next.Id, NextLessonTitleEn = next.TitleEn, NextLessonTitleAr = next.TitleAr };
        }).ToList();
    }

    public async Task<PagedResultDto<CourseWithCurriculumDto>> GetAdminCoursesPageAsync(
        CourseStatus? status, string? search, int page, int pageSize, CancellationToken ct = default)
    {
        pageSize = Math.Clamp(pageSize, 5, 100);
        var query = dbContext.Courses.AsNoTracking();

        if (status.HasValue)
            query = query.Where(c => c.Status == status.Value);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            query = query.Where(c => c.TitleEn.Contains(s) || c.TitleAr.Contains(s) || c.Slug.Contains(s)
                || (c.InstructorProfile != null && c.InstructorProfile.FullNameEn.Contains(s)));
        }

        var window = await query.CountPageAsync(page, pageSize, ct);

        var entities = await query
            .AsSplitQuery()
            .Include(c => c.Category)
            .Include(c => c.InstructorProfile)
            .Include(c => c.Sections)
                .ThenInclude(s => s.Lectures)
            .OrderByDescending(c => c.CreatedAtUtc).ThenBy(c => c.Id)
            .Page(window)
            .ToListAsync(ct);

        return new PagedResultDto<CourseWithCurriculumDto>(
            entities.Select(MapToCourseWithCurriculum).ToList(), window.Page, window.Size, window.Total, window.TotalPages);
    }

    public async Task<CourseWithCurriculumDto?> GetInstructorCourseCurriculumAsync(string applicationUserId, Guid courseId, CancellationToken ct = default)
    {
        var course = await dbContext.Courses
            .AsNoTracking()
            .AsSplitQuery()
            .Include(c => c.Category)
            .Include(c => c.InstructorProfile)
            .Include(c => c.Sections)
                .ThenInclude(s => s.Lectures)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.InstructorProfile != null && c.InstructorProfile.ApplicationUserId == applicationUserId, ct);
        return course is null ? null : MapToCourseWithCurriculum(course);
    }

    public async Task<IReadOnlyList<CategoryHierarchyDto>> GetAdminCategoriesAsync(CancellationToken ct = default)
        => await hybridCache.GetOrCreateAsync(
            "categories:admin",
            async cancel => await dbContext.Categories
                .AsNoTracking()
                .OrderBy(cat => cat.NameEn).ThenBy(cat => cat.Id)
                .Select(cat => new CategoryHierarchyDto(
                    cat.Id, cat.NameEn, cat.NameAr, cat.Slug, cat.Courses.Count, Array.Empty<CategoryHierarchyDto>())
                { RowVersion = cat.RowVersion })
                .ToListAsync(cancel),
            AdminStatsCacheOptions,
            tags: ["public", "categories", "admin-stats"],
            cancellationToken: ct);

    // An options list (the new course form), not a display list: it needs all the instructors, like the categories. The instructors page is paged
    // (GetAdminInstructorsPageQuery); Take(20) used to hide the twenty-first instructor from the dropdown. Names only: the
    // picker shows nothing else, and four bios of up to 4000 characters were read for every instructor.
    public async Task<IReadOnlyList<InstructorCardDto>> GetInstructorOptionsAsync(CancellationToken ct = default)
        => await dbContext.InstructorProfiles
            .AsNoTracking()
            .OrderBy(i => i.FullNameEn).ThenBy(i => i.Id)
            .Select(i => new InstructorCardDto(
                i.Id,
                i.FullNameEn,
                i.FullNameAr,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                null,
                0m,
                i.Courses.Count))
            .ToListAsync(ct);

    private static CourseWithCurriculumDto MapToCourseWithCurriculum(Course c)
    {
        var sections = c.Sections
            .OrderBy(s => s.DisplayOrder)
            .Select(s => new CourseSectionDto(
                s.Id,
                s.TitleEn,
                s.TitleAr,
                s.DisplayOrder,
                s.Lectures
                    .OrderBy(l => l.DisplayOrder)
                    .ThenBy(l => l.Id) // Guid v7 is time ordered: it breaks ties in the ordering
                                       // This DTO is used only in the instructor/admin dashboard, so we send the actual video link to the edit form
                    .Select(l => new CourseLectureDto(
                        l.Id, l.TitleEn, l.TitleAr, l.DurationFormatted, l.IsFreePreview, l.DisplayOrder,
                        Attachments: null,
                        PreviewEmbedUrl: l.VideoEmbedUrl ?? l.VideoUrl)
                    { RowVersion = l.RowVersion })
                    .ToList())
            { RowVersion = s.RowVersion })
            .ToList();

        return new CourseWithCurriculumDto(
            c.Id,
            c.TitleEn,
            c.TitleAr,
            c.Slug,
            c.DescriptionEn,
            c.DescriptionAr,
            c.Price,
            c.ThumbnailUrl,
            c.PromoVideoEmbedUrl,
            c.CategoryId,
            c.TotalDurationMinutes,
            c.IsPopular,
            c.Status,
            c.EnrolledStudentsCount,
            c.Category?.NameEn ?? string.Empty,
            c.Category?.NameAr ?? string.Empty,
            c.InstructorProfile?.FullNameEn ?? "Instructor",
            c.InstructorProfile?.FullNameAr ?? "المدرّس",
            sections)
        {
            AdminReviewNotes = c.AdminReviewNotes,
            // The admin's Publish/Reject/Archive buttons send it back, like the edit form.
            RowVersion = c.EditVersion.ToByteArray(),
            CanPublish = c.HasCurriculum(),
            SlugAr = c.SlugAr
        };
    }
}
