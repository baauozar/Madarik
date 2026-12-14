using Madarik.Application.Features.Courses.DTOs;
using Madarik.Application.Features.Instructors.DTOs;
using Madarik.Domain.Enums;

namespace Madarik.Application.Features.Dashboards.DTOs;

public sealed record PagedResultDto<T>(
    IReadOnlyList<T> Items,
    int CurrentPage,
    int PageSize,
    int TotalCount,
    int TotalPages);

public sealed record AdminStatsSnapshotDto(
    int TotalCourses,
    int TotalInstructors,
    int TotalStudents,
    decimal TotalDemoRevenue,
    int UnreadMessagesCount,
    int PendingReviewCourses,
    int PendingOutboxCount);

public sealed record CourseWithCurriculumDto(
    Guid Id,
    string TitleEn,
    string TitleAr,
    string Slug,
    string DescriptionEn,
    string DescriptionAr,
    decimal Price,
    string ThumbnailUrl,
    string PromoVideoEmbedUrl,
    Guid CategoryId,
    int TotalDurationMinutes,
    bool IsPopular,
    CourseStatus Status,
    int EnrolledStudentsCount,
    string CategoryNameEn,
    string CategoryNameAr,
    string InstructorNameEn,
    string InstructorNameAr,
    IReadOnlyList<CourseSectionDto> Sections) : ICourseDetailsFields
{
    /// <summary>The admin's notes when rejecting/reviewing the course (shown to the instructor on their courses page).</summary>
    public string? AdminReviewNotes { get; init; }

    /// <summary>The row's version for the edit form (sent back with the save to detect a concurrent edit).</summary>
    public byte[]? RowVersion { get; init; }

    /// <summary>Passes the publish gate (<c>Course.HasCurriculum</c>: a section with a lesson); set by the admin course list.</summary>
    public bool CanPublish { get; init; }

    /// <summary>The Arabic course address (/courses/{SlugAr}); empty = the English slug serves both.</summary>
    public string? SlugAr { get; init; }

    public bool SequentialLectures { get; init; }
    public bool CapstoneEnabled { get; init; }
    public string? CapstoneBriefEn { get; init; }
    public string? CapstoneBriefAr { get; init; }

    private readonly int? _sectionsCount;
    private readonly int? _lecturesCount;

    /// <summary>From <see cref="Sections"/>, or set by a list that does not load the curriculum (the instructor's courses).</summary>
    public int TotalSectionsCount { get => _sectionsCount ?? Sections?.Count ?? 0; init => _sectionsCount = value; }

    /// <inheritdoc cref="TotalSectionsCount"/>
    public int TotalLecturesCount { get => _lecturesCount ?? Sections?.Sum(s => s.Lectures?.Count ?? 0) ?? 0; init => _lecturesCount = value; }

    public string FormattedTotalLength => $"{TotalDurationMinutes / 60}h {TotalDurationMinutes % 60}m";
}

public sealed record StudentEnrollmentItemDto(
    Guid EnrollmentId,
    Guid CourseId,
    string StudentNameEn,
    string StudentNameAr,
    string CourseTitleEn,
    string CourseTitleAr,
    string CourseSlug,
    string ThumbnailUrl,
    string InstructorNameEn,
    string InstructorNameAr,
    int ProgressPercentage,
    bool IsCompleted,
    DateTime EnrolledAtUtc,
    string CertificateVerificationCode = "")
{
    /// <summary>
    /// The first lesson the student has not finished, in syllabus order (the one the classroom opens), or null when every
    /// lesson is done or the course has none. Filled by the student dashboard only.
    /// </summary>
    public Guid? NextLessonId { get; init; }

    public string? NextLessonTitleEn { get; init; }
    public string? NextLessonTitleAr { get; init; }
}

public sealed record ContactMessageItemDto(
    Guid Id,
    string FullName,
    string Phone,
    string Email,
    string Subject,
    string Message,
    bool IsRead,
    DateTime CreatedAtUtc)
{
    /// <summary>New, Replied or Closed.</summary>
    public ContactMessageStatus Status { get; init; }
    public ContactMessageTopic Topic { get; init; }
    /// <summary>Sent by a signed-in account (a student), not a visitor.</summary>
    public bool IsFromStudent { get; init; }
    /// <summary>The message is about one of the sender's orders.</summary>
    public bool HasOrder { get; init; }
}

public sealed record AdminDashboardDto(
    int TotalCourses,
    int TotalInstructors,
    int TotalStudents,
    decimal EstimatedRevenue,
    int UnreadMessagesCount,
    int PendingReviewCourses,
    int PendingOutboxCount,
    IReadOnlyList<CourseWithCurriculumDto> RecentCourses,
    IReadOnlyList<InstructorCardDto> AllInstructors,
    IReadOnlyList<CategoryHierarchyDto> AllCategories,
    IReadOnlyList<ContactMessageItemDto> RecentMessages)
{
    public decimal DemoRevenue => EstimatedRevenue;

    /// <summary>Enrollments in the last <see cref="EnrollmentTrend.Days"/> days across the whole platform.</summary>
    public IReadOnlyList<DailyCountDto> EnrollmentTrend { get; init; } = [];

    /// <summary>Instructor profile changes waiting for a decision; read live (not cached with the other figures).</summary>
    public int PendingProfileChangesCount { get; init; }
}

public sealed record InstructorAttentionCountsDto(int PendingSubmissions, int UnresolvedQuestions);

public sealed record InstructorDashboardDto(
    Guid InstructorProfileId,
    string FullNameEn,
    string FullNameAr,
    string TitleEn,
    string TitleAr,
    decimal AverageRating,
    int TotalCoursesCount,
    int TotalStudentsCount,
    decimal TotalRevenue,
    IReadOnlyList<CourseWithCurriculumDto> MyCourses,
    IReadOnlyList<CategoryHierarchyDto> AvailableCategories)
{
    public int TotalStudentsEnrolled => TotalStudentsCount;
    public decimal TotalEarnings => TotalRevenue;
    public decimal DemoRevenue => TotalRevenue;

    /// <summary>
    /// False for an account with the Instructor role but no InstructorProfile (an admin): a course needs an owner profile,
    /// so such an account is not offered "create course" and the create endpoints send it back to the dashboard.
    /// </summary>
    public bool HasProfile => InstructorProfileId != Guid.Empty;

    /// <summary>Enrollments in the last <see cref="EnrollmentTrend.Days"/> days in this instructor's courses only.</summary>
    public IReadOnlyList<DailyCountDto> EnrollmentTrend { get; init; } = [];

    /// <summary>
    /// Final projects in this instructor's courses still waiting for a review (the "Needs you" list). Filled only by
    /// GetInstructorDashboardQuery with WithAttentionCounts (the dashboard page); 0 elsewhere.
    /// </summary>
    public int PendingSubmissionsCount { get; init; }

    /// <summary>
    /// Questions in this instructor's courses that are neither resolved nor hidden: the same count the question inbox
    /// shows under its default filter, so the link lands on exactly these.
    /// </summary>
    public int UnresolvedQuestionsCount { get; init; }

    public bool NeedsAttention => PendingSubmissionsCount + UnresolvedQuestionsCount > 0;
}

public sealed record StudentDashboardDto(
    string StudentUserId,
    string StudentNameEn,
    string StudentNameAr,
    int EnrolledCoursesCount,
    int CompletedCoursesCount,
    int InProgressCoursesCount,
    IReadOnlyList<StudentEnrollmentItemDto> MyEnrollments,
    IReadOnlyList<CourseCardDto> RecommendedCourses)
{
    /// <summary>
    /// With no resume data, the "continue" panel offers this course's next lesson ("Start"): the most recently joined
    /// course that is not finished and still has a lesson to watch. Null when there is none.
    /// </summary>
    public StudentEnrollmentItemDto? StartHere
        => MyEnrollments.FirstOrDefault(e => !e.IsCompleted && e.NextLessonId is not null);
}
