using Madarik.Domain.Enums;

namespace Madarik.Application.Features.Classroom.DTOs;

// ==================== 1. CLASSROOM SYLLABUS & QUIZ DTOs ====================
public sealed record ClassroomLectureItemDto(
    Guid Id,
    string TitleEn,
    string TitleAr,
    string DurationFormatted,
    int DisplayOrder,
    bool IsCompleted,
    // A course with a mandatory order: a lesson after the first incomplete one is locked.
    bool IsLocked = false);

public sealed record ClassroomQuestionDto(
    Guid Id,
    string QuestionTextEn,
    string QuestionTextAr,
    string OptionA,
    string OptionB,
    string OptionC,
    string OptionD);

public sealed record ClassroomQuizDto(
    Guid Id,
    Guid CourseSectionId,
    string TitleEn,
    string TitleAr,
    int PassingScorePercentage,
    int? BestScorePercentage,
    bool IsPassed,
    // Attempts inside the current window (Classroom:QuizAttemptWindowHours), not all attempts since the beginning.
    int AttemptsUsed,
    int MaxAttempts,
    IReadOnlyList<ClassroomQuestionDto> Questions,
    // When an attempt becomes available again, once all attempts are used.
    DateTime? NextAttemptAtUtc = null);

public sealed record ClassroomSectionItemDto(
    Guid Id,
    string TitleEn,
    string TitleAr,
    int DisplayOrder,
    IReadOnlyList<ClassroomLectureItemDto> Lectures,
    ClassroomQuizDto? SectionQuiz)
{
    /// <summary>Finished lessons in this section (the syllabus shows "2 / 4" beside the section title).</summary>
    public int CompletedLecturesCount => Lectures.Count(l => l.IsCompleted);

    public int TotalLecturesCount => Lectures.Count;
}

public sealed record ProjectSubmissionDto(
    Guid Id,
    Guid EnrollmentId,
    string CourseTitleEn,
    string CourseTitleAr,
    string StudentName,
    string GitHubRepositoryUrl,
    string? StudentNotes,
    string? InstructorFeedback,
    SubmissionStatus Status,
    DateTime SubmittedAtUtc);

public sealed record ClassroomViewDto(
    Guid EnrollmentId,
    Guid CourseId,
    string CourseSlug,
    string CourseTitleEn,
    string CourseTitleAr,
    string PromoVideoEmbedUrl,
    int ProgressPercentage,
    bool IsCompleted,
    string CertificateVerificationCode,
    bool HasNoLectures,
    ClassroomLectureItemDto? ActiveLecture,
    Guid? NextLectureId,
    IReadOnlyList<ClassroomSectionItemDto> Sections,
    ProjectSubmissionDto? LatestProjectSubmission)
{
    public bool SequentialLectures { get; init; }
    public bool CapstoneEnabled { get; init; }
    public string? CapstoneBriefEn { get; init; }
    public string? CapstoneBriefAr { get; init; }

    /// <summary>The student asked for a locked lesson, so the classroom opened the first incomplete lesson instead.</summary>
    public bool RequestedLectureLocked { get; init; }

    /// <summary>Finished lessons across the course, for the counted line in the syllabus head ("3 of 10 lessons").</summary>
    public int CompletedLecturesCount => Sections.Sum(s => s.CompletedLecturesCount);

    public int TotalLecturesCount => Sections.Sum(s => s.TotalLecturesCount);

    /// <summary>The latest submission, accepted or under review: no new submission until a change is requested.</summary>
    public bool CanSubmitProject => CapstoneEnabled &&
        LatestProjectSubmission?.Status is not (SubmissionStatus.Approved or SubmissionStatus.PendingReview);

    // Supports the call with 13 parameters (without HasNoLectures)
    public ClassroomViewDto(
        Guid enrollmentId,
        Guid courseId,
        string courseSlug,
        string courseTitleEn,
        string courseTitleAr,
        string promoVideoEmbedUrl,
        int progressPercentage,
        bool isCompleted,
        string certificateVerificationCode,
        ClassroomLectureItemDto? activeLecture,
        Guid? nextLectureId,
        IReadOnlyList<ClassroomSectionItemDto> sections,
        ProjectSubmissionDto? latestProjectSubmission)
        : this(
            enrollmentId,
            courseId,
            courseSlug,
            courseTitleEn,
            courseTitleAr,
            promoVideoEmbedUrl,
            progressPercentage,
            isCompleted,
            certificateVerificationCode,
            activeLecture is null,
            activeLecture,
            nextLectureId,
            sections,
            latestProjectSubmission)
    {
    }
}

// ==================== 2. ENGAGEMENT, Q&A, NOTES & ATTACHMENTS DTOs ====================
public sealed record LectureAnswerDto(
    Guid Id,
    string AuthorName,
    bool IsInstructorReply,
    string AnswerText,
    DateTime CreatedAtUtc)
{
    /// <summary>The viewer wrote this reply: the classroom offers "Delete" on it.</summary>
    public bool IsMine { get; init; }
}

public sealed record LectureQuestionDto(
    Guid Id,
    string AuthorName,
    int VideoTimestampSeconds,
    string FormattedTimestamp,
    string QuestionText,
    bool IsResolved,
    bool IsReported,
    bool IsHidden,
    DateTime CreatedAtUtc,
    IReadOnlyList<LectureAnswerDto> Answers)
{
    // Supports the call with 8 parameters (without IsReported and IsHidden)
    public LectureQuestionDto(
        Guid id,
        string authorName,
        int videoTimestampSeconds,
        string formattedTimestamp,
        string questionText,
        bool isResolved,
        DateTime createdAtUtc,
        IReadOnlyList<LectureAnswerDto> answers)
        : this(id, authorName, videoTimestampSeconds, formattedTimestamp, questionText, isResolved, false, false, createdAtUtc, answers)
    {
    }

    /// <summary>The viewer asked this question: the classroom offers "Delete" on it.</summary>
    public bool IsMine { get; init; }
}

public sealed record StudentLectureNoteDto(
    Guid Id,
    int VideoTimestampSeconds,
    string FormattedTimestamp,
    string NoteContent,
    DateTime CreatedAtUtc);

public sealed record LectureAttachmentDto(
    Guid Id,
    string TitleEn,
    string TitleAr,
    string FileUrl,
    long FileSizeBytes);

public sealed record LectureEngagementBundleDto(
    int ResumeAtSecond,
    bool CanModerateQuestions,
    IReadOnlyList<LectureAttachmentDto> Attachments,
    IReadOnlyList<StudentLectureNoteDto> MyNotes,
    IReadOnlyList<LectureQuestionDto> Questions,
    int QuestionsPage = 1,
    int TotalQuestionsCount = 0,
    bool HasMoreQuestions = false,
    int PlayedSeconds = 0,
    int? RequiredWatchSeconds = null)
{
    // Supports the call with 4 parameters
    public LectureEngagementBundleDto(
        int resumeAtSecond,
        IReadOnlyList<LectureAttachmentDto> attachments,
        IReadOnlyList<StudentLectureNoteDto> myNotes,
        IReadOnlyList<LectureQuestionDto> questions)
        : this(resumeAtSecond, false, attachments, myNotes, questions, 1, questions.Count, false)
    {
    }

    // Supports the call with 7 parameters
    public LectureEngagementBundleDto(
        int resumeAtSecond,
        IReadOnlyList<LectureAttachmentDto> attachments,
        IReadOnlyList<StudentLectureNoteDto> myNotes,
        IReadOnlyList<LectureQuestionDto> questions,
        int questionsPage,
        int totalQuestionsCount,
        bool hasMoreQuestions)
        : this(resumeAtSecond, false, attachments, myNotes, questions, questionsPage, totalQuestionsCount, hasMoreQuestions)
    {
    }
}

public sealed record AskQuestionResultDto(
    Guid QuestionId,
    string? CourseInstructorUserId);

// ==================== 3. ANALYTICS & FINANCIAL LEDGER DTOs ====================
public sealed record LectureDropOffAnalyticsItemDto(
    Guid LectureId,
    string SectionTitleEn,
    string SectionTitleAr,
    string LectureTitleEn,
    string LectureTitleAr,
    int CompletedStudentsCount,
    int TotalEnrolledCount,
    int CompletionRatePercentage);

public sealed record FinancialLedgerSummaryDto(
    decimal GrossRevenue,
    decimal PlatformFeeTotal,
    decimal InstructorNetPayoutTotal,
    int TotalPaidOrdersCount,
    IReadOnlyList<OrderLedgerItemDto> RecentOrders);

public sealed record OrderLedgerItemDto(
    Guid OrderId,
    string CourseTitleEn,
    string CourseTitleAr,
    string InstructorNameEn,
    string InstructorNameAr,
    decimal GrossAmount,
    decimal PlatformShare,
    decimal InstructorNetShare,
    string PaymentReference,
    DateTime PaidAtUtc)
{
    /// <summary>Whole days since the payment date (the order's creation date if it has none) (RefundPolicy.OrderAgeDays).</summary>
    public int OrderAgeDays { get; init; }

    /// <summary>The student's progress in the course (0 when the enrollment is gone).</summary>
    public int CompletionPercent { get; init; }

    /// <summary>Older than RefundPolicy.WindowDays or at least RefundPolicy.CompletionLimitPercent done: the admin is warned.</summary>
    public bool IsOutsidePolicy { get; init; }
}
