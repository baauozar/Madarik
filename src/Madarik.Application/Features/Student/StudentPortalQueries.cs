// Student portal queries: smart resume + latest projects, certificates, the receipt.
using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Constants;
using Madarik.Domain.Enums;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Student;

// ═══════════ Student dashboard: last lesson + latest projects ═══════════

public sealed record SmartResumeCourseBannerDto(
    string CourseSlug,
    string CourseTitleEn,
    string CourseTitleAr,
    Guid LectureId,
    string LectureTitleEn,
    string LectureTitleAr,
    int LastWatchedSecond,
    string FormattedTimestamp,
    int CourseProgressPercentage,
    int LessonNumber = 0);

public sealed record StudentDashboardExtrasDto(
    SmartResumeCourseBannerDto? SmartResume,
    IReadOnlyList<ProjectSubmissionDto> RecentSubmissions);

public sealed record GetStudentDashboardExtrasQuery : IQuery<StudentDashboardExtrasDto>;

public sealed class GetStudentDashboardExtrasQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetStudentDashboardExtrasQuery, StudentDashboardExtrasDto>
{
    public async ValueTask<StudentDashboardExtrasDto> Handle(GetStudentDashboardExtrasQuery request, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;

        var latest = await dbContext.LectureCompletions
            .AsNoTracking()
            .Where(lc => lc.Enrollment != null &&
                         lc.Enrollment.StudentUserId == userId &&
                         lc.CourseLecture != null &&
                         lc.CourseLecture.CourseSection != null &&
                         lc.CourseLecture.CourseSection.Course != null)
            .OrderByDescending(lc => lc.CompletedAtUtc)
            .Select(lc => new
            {
                CourseSlug = lc.CourseLecture!.CourseSection!.Course!.Slug,
                CourseTitleEn = lc.CourseLecture.CourseSection.Course.TitleEn,
                CourseTitleAr = lc.CourseLecture.CourseSection.Course.TitleAr,
                LectureId = lc.CourseLectureId,
                LectureTitleEn = lc.CourseLecture.TitleEn,
                LectureTitleAr = lc.CourseLecture.TitleAr,
                lc.LastWatchedSecond,
                Progress = lc.Enrollment!.ProgressPercentage
            })
            .FirstOrDefaultAsync(ct);

        SmartResumeCourseBannerDto? resume = null;
        if (latest is not null)
        {
            var secs = Math.Max(0, latest.LastWatchedSecond);
            // The lesson's place in the course (sections in order, then lessons), for the chip beside the card.
            var lessonIds = await dbContext.CourseLectures
                .AsNoTracking()
                .Where(l => l.CourseSection != null && l.CourseSection.Course != null && l.CourseSection.Course.Slug == latest.CourseSlug)
                .OrderBy(l => l.CourseSection!.DisplayOrder).ThenBy(l => l.DisplayOrder)
                .Select(l => l.Id)
                .ToListAsync(ct);
            var lessonNumber = lessonIds.IndexOf(latest.LectureId) + 1;
            resume = new SmartResumeCourseBannerDto(
                latest.CourseSlug, latest.CourseTitleEn, latest.CourseTitleAr,
                latest.LectureId, latest.LectureTitleEn, latest.LectureTitleAr,
                secs, Madarik.Domain.Common.ClockText.FromSeconds(secs), latest.Progress, lessonNumber);
        }

        var submissions = await dbContext.ProjectSubmissions
            .AsNoTracking()
            .Where(p => p.StudentUserId == userId && p.Enrollment != null && p.Enrollment.Course != null)
            .OrderByDescending(p => p.SubmittedAtUtc)
            .Take(5)
            .Select(p => new ProjectSubmissionDto(
                p.Id, p.EnrollmentId, p.Enrollment!.Course!.TitleEn, p.Enrollment.Course.TitleAr,
                p.StudentName, p.GitHubRepositoryUrl, p.StudentNotes, p.InstructorFeedback, p.Status, p.SubmittedAtUtc))
            .ToListAsync(ct);

        return new StudentDashboardExtrasDto(resume, submissions);
    }
}

// ═══════════ My certificates ═══════════

public sealed record StudentCertificateDto(
    Guid EnrollmentId,
    string VerificationCode,
    string CourseTitleEn,
    string CourseTitleAr,
    string CourseSlug,
    string InstructorNameEn,
    string InstructorNameAr,
    DateTime CompletedAtUtc);

public sealed record GetMyCertificatesQuery : IQuery<IReadOnlyList<StudentCertificateDto>>;

public sealed class GetMyCertificatesQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetMyCertificatesQuery, IReadOnlyList<StudentCertificateDto>>
{
    public async ValueTask<IReadOnlyList<StudentCertificateDto>> Handle(GetMyCertificatesQuery request, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;
        return await dbContext.Enrollments
            .AsNoTracking()
            .Where(e => e.StudentUserId == userId && e.IsCompleted && e.CertificateVerificationCode != null && e.Course != null)
            .OrderByDescending(e => e.CompletedAtUtc)
            .Select(e => new StudentCertificateDto(
                e.Id,
                e.CertificateVerificationCode!,
                e.Course!.TitleEn,
                e.Course.TitleAr,
                e.Course.Slug,
                e.Course.InstructorProfile != null ? e.Course.InstructorProfile.FullNameEn : "Instructor",
                e.Course.InstructorProfile != null ? e.Course.InstructorProfile.FullNameAr : "المدرّس",
                e.CompletedAtUtc ?? e.EnrolledAtUtc))
            .ToListAsync(ct);
    }
}

// ═══════════ Order receipt ═══════════
// Payment is a demo (Payments:Mode=Demo), so the receipt does not claim to be a tax invoice: no tax number and no value added tax.

public sealed record OrderReceiptDto(
    Guid OrderId,
    string ReceiptNumber,
    string BuyerNameEn,
    string BuyerNameAr,
    string? BuyerEmail,
    string CourseTitleEn,
    string CourseTitleAr,
    string InstructorNameEn,
    string InstructorNameAr,
    decimal TotalPaid,
    string? AppliedCouponCode,
    DateTime IssuedAtUtc);

public sealed record GetOrderReceiptQuery(Guid OrderId) : IQuery<OrderReceiptDto?>;

public sealed class GetOrderReceiptQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser, IUserDirectory userDirectory)
    : IQueryHandler<GetOrderReceiptQuery, OrderReceiptDto?>
{
    public async ValueTask<OrderReceiptDto?> Handle(GetOrderReceiptQuery request, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;
        var isAdmin = currentUser.IsInRole(AppRoles.Admin);

        var order = await dbContext.Orders
            .AsNoTracking()
            .Where(o => o.Id == request.OrderId && o.Status == OrderStatus.Paid && (o.StudentUserId == userId || isAdmin))
            .Select(o => new
            {
                o.Id,
                o.PaymentReference,
                o.StudentUserId,
                o.BuyerEmail,
                o.Amount,
                o.AppliedCouponCode,
                PaidAt = o.PaidAtUtc ?? o.CreatedAtUtc,
                CourseTitleEn = o.Course != null ? o.Course.TitleEn : "Course",
                CourseTitleAr = o.Course != null ? o.Course.TitleAr : "دورة",
                InstructorNameEn = o.Course != null && o.Course.InstructorProfile != null ? o.Course.InstructorProfile.FullNameEn : "Madarik instructor",
                InstructorNameAr = o.Course != null && o.Course.InstructorProfile != null ? o.Course.InstructorProfile.FullNameAr : "المدرّس"
            })
            .FirstOrDefaultAsync(ct);

        if (order is null)
            return null;

        // The real buyer's name (the receipt used to show the name of whoever viewed it, so the admin saw their own name on a student's receipt)
        var (nameEn, nameAr) = await userDirectory.GetDisplayNamesAsync(order.StudentUserId, ct);

        return new OrderReceiptDto(
            order.Id,
            (order.PaymentReference ?? "DEMO").ToUpperInvariant(),
            nameEn ?? order.BuyerEmail ?? "Student",
            nameAr ?? nameEn ?? order.BuyerEmail ?? "طالب",
            order.BuyerEmail,
            order.CourseTitleEn,
            order.CourseTitleAr,
            order.InstructorNameEn,
            order.InstructorNameAr,
            order.Amount,
            order.AppliedCouponCode,
            order.PaidAt);
    }
}

// ═══════════ Course announcements inside the classroom ═══════════

public sealed record CourseAnnouncementBannerDto(
    Guid Id,
    string Title,
    string Content,
    bool IsPinned,
    DateTime CreatedAtUtc);

/// <summary>
/// The latest 3 announcements (pinned first). The handler checks the classroom itself (enrolled student, the course's
/// instructor, admin) instead of trusting the caller to have run GetClassroomQuery first; anyone else gets "not found".
/// </summary>
public sealed record GetClassroomAnnouncementsQuery(Guid CourseId) : IQuery<IReadOnlyList<CourseAnnouncementBannerDto>>;

public sealed class GetClassroomAnnouncementsQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser, IClassroomAccess classroomAccess)
    : IQueryHandler<GetClassroomAnnouncementsQuery, IReadOnlyList<CourseAnnouncementBannerDto>>
{
    public async ValueTask<IReadOnlyList<CourseAnnouncementBannerDto>> Handle(GetClassroomAnnouncementsQuery request, CancellationToken ct)
    {
        if (!await classroomAccess.CanAccessClassroomAsync(currentUser.UserId ?? string.Empty, request.CourseId, ct))
            throw new NotFoundException("Course", request.CourseId);

        return await dbContext.CourseAnnouncements
            .AsNoTracking()
            .Where(a => a.CourseId == request.CourseId)
            .OrderByDescending(a => a.IsPinned)
            .ThenByDescending(a => a.CreatedAtUtc)
            .Take(3)
            .Select(a => new CourseAnnouncementBannerDto(a.Id, a.Title, a.Content, a.IsPinned, a.CreatedAtUtc))
            .ToListAsync(ct);
    }
}

// ═══════════ Download a lesson attachment ═══════════

/// <summary>
/// The attachment's original link for whoever enters the classroom of its course (enrolled student, the course's instructor, admin) through <see cref="IClassroomAccess"/>,
/// otherwise null: an existing attachment for a non-enrolled user and a missing attachment look the same, so its existence is not known from outside.
/// </summary>
public sealed record GetAttachmentForDownloadQuery(Guid AttachmentId) : IQuery<string?>;

public sealed class GetAttachmentForDownloadQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser, IClassroomAccess classroomAccess)
    : IQueryHandler<GetAttachmentForDownloadQuery, string?>
{
    public async ValueTask<string?> Handle(GetAttachmentForDownloadQuery request, CancellationToken ct)
    {
        var attachment = await dbContext.LectureAttachments
            .AsNoTracking()
            .Where(a => a.Id == request.AttachmentId && a.CourseLecture != null && a.CourseLecture.CourseSection != null)
            .Select(a => new { a.FileUrl, CourseId = a.CourseLecture!.CourseSection!.CourseId })
            .FirstOrDefaultAsync(ct);

        var userId = currentUser.UserId ?? string.Empty;
        return attachment is not null && await classroomAccess.CanAccessClassroomAsync(userId, attachment.CourseId, ct)
            ? attachment.FileUrl
            : null;
    }
}

// ═══════════ Profile: orders, name sync, data export ═══════════

public sealed record StudentOrderInvoiceItemDto(
    Guid OrderId,
    string PaymentReference,
    string CourseTitleEn,
    string CourseTitleAr,
    decimal Amount,
    OrderStatus Status,
    DateTime PaidAtUtc);

public sealed record GetMyOrdersQuery : IQuery<IReadOnlyList<StudentOrderInvoiceItemDto>>;

public sealed class GetMyOrdersQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetMyOrdersQuery, IReadOnlyList<StudentOrderInvoiceItemDto>>
{
    public async ValueTask<IReadOnlyList<StudentOrderInvoiceItemDto>> Handle(GetMyOrdersQuery request, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;
        return await dbContext.Orders
            .AsNoTracking()
            .Where(o => o.StudentUserId == userId)
            .OrderByDescending(o => o.CreatedAtUtc)
            .Select(o => new StudentOrderInvoiceItemDto(
                o.Id,
                o.PaymentReference ?? "DEMO",
                o.Course != null ? o.Course.TitleEn : "Course",
                o.Course != null ? o.Course.TitleAr : "دورة",
                o.Amount,
                o.Status,
                o.PaidAtUtc ?? o.CreatedAtUtc))
            .ToListAsync(ct);
    }
}

/// <summary>
/// Changes the learner's name on their account and in incomplete courses only, in one save (it was in the controller in two steps
/// with no length check, and the result of UpdateAsync was ignored). Issued certificates keep the name they had at issue time.
/// </summary>
public sealed record UpdateMyNameCommand(string FullNameEn, string FullNameAr) : ICommand<bool>;

public sealed class UpdateMyNameCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser, IUserProfileWriter profileWriter)
    : ICommandHandler<UpdateMyNameCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateMyNameCommand request, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;
        var fullNameEn = request.FullNameEn.Trim();
        var fullNameAr = request.FullNameAr.Trim();

        if (!await profileWriter.StageFullNameAsync(userId, fullNameEn, fullNameAr, ct))
            return false;

        var activeEnrollments = await dbContext.Enrollments
            .Where(e => e.StudentUserId == userId && !e.IsCompleted)
            .ToListAsync(ct);
        foreach (var enrollment in activeEnrollments)
            enrollment.RenameStudent(fullNameEn, fullNameAr);

        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

public sealed record DataExportEnrollmentDto(Guid Id, string CourseTitleEn, int ProgressPercentage, bool IsCompleted, string? CertificateVerificationCode, DateTime EnrolledAtUtc, DateTime? CompletedAtUtc);
public sealed record DataExportNoteDto(Guid CourseLectureId, int VideoTimestampSeconds, string NoteContent, DateTime CreatedAtUtc);
public sealed record DataExportSubmissionDto(string GitHubRepositoryUrl, string Status, string? InstructorFeedback, DateTime SubmittedAtUtc);

public sealed record DataExportSavedCourseDto(Guid CourseId, string CourseTitleEn, DateTime SavedAtUtc);
public sealed record DataExportNoticeDto(string Kind, string TextEn, string TextAr, string? LinkPath, DateTime CreatedAtUtc, DateTime? ReadAtUtc);
public sealed record DataExportReportDto(string Target, Guid TargetId, string Reason, string? Note, string Status, DateTime ReportedAtUtc);
public sealed record DataExportMessageDto(Guid Id, string Topic, string Subject, string Message, string Status, Guid? OrderId, DateTime SentAtUtc);
/// <summary>One staff email in the student's data export.</summary>
/// <param name="Body">The reply's text as the staff wrote it (the small mail markup, never HTML).</param>
public sealed record DataExportStaffEmailDto(Guid Id, Guid? ContactMessageId, string Subject, string Body, DateTime SentAtUtc);

public sealed record MyLearningDataExportDto(
    IReadOnlyList<DataExportEnrollmentDto> Enrollments,
    IReadOnlyList<DataExportNoteDto> StudyNotes,
    IReadOnlyList<DataExportSubmissionDto> CapstoneSubmissions)
{
    /// <summary>Saved for later, including courses that are unpublished now.</summary>
    public IReadOnlyList<DataExportSavedCourseDto> SavedCourses { get; init; } = [];
    /// <summary>The weekly goal in study days, or null when never changed (the default applies).</summary>
    public int? WeeklyGoalDays { get; init; }
    /// <summary>The inbox.</summary>
    public IReadOnlyList<DataExportNoticeDto> Notices { get; init; } = [];
    /// <summary>Reports this account filed.</summary>
    public IReadOnlyList<DataExportReportDto> ReportsFiled { get; init; } = [];
    /// <summary>Messages this account sent to the staff.</summary>
    public IReadOnlyList<DataExportMessageDto> Messages { get; init; } = [];
    /// <summary>Staff emails to this account: the replies to its messages and the emails sent to its address.</summary>
    public IReadOnlyList<DataExportStaffEmailDto> StaffEmails { get; init; } = [];
}

/// <summary>The student's own learning data for export (the right of access to data). The account data itself is added in the web layer from Identity.</summary>
public sealed record GetMyLearningDataExportQuery : IQuery<MyLearningDataExportDto>;

public sealed class GetMyLearningDataExportQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetMyLearningDataExportQuery, MyLearningDataExportDto>
{
    public async ValueTask<MyLearningDataExportDto> Handle(GetMyLearningDataExportQuery request, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;

        var enrollments = await dbContext.Enrollments
            .AsNoTracking()
            .Where(e => e.StudentUserId == userId)
            .Select(e => new DataExportEnrollmentDto(
                e.Id,
                e.Course != null ? e.Course.TitleEn : "",
                e.ProgressPercentage,
                e.IsCompleted,
                e.CertificateVerificationCode,
                e.EnrolledAtUtc,
                e.CompletedAtUtc))
            .ToListAsync(ct);

        var notes = await dbContext.StudentLectureNotes
            .AsNoTracking()
            .Where(n => n.StudentUserId == userId)
            .Select(n => new DataExportNoteDto(n.CourseLectureId, n.VideoTimestampSeconds, n.NoteContent, n.CreatedAtUtc))
            .ToListAsync(ct);

        var submissions = await dbContext.ProjectSubmissions
            .AsNoTracking()
            .Where(p => p.StudentUserId == userId)
            .Select(p => new DataExportSubmissionDto(p.GitHubRepositoryUrl, p.Status.ToString(), p.InstructorFeedback, p.SubmittedAtUtc))
            .ToListAsync(ct);

        var saved = await dbContext.SavedCourses
            .AsNoTracking()
            .Where(s => s.StudentUserId == userId)
            .OrderByDescending(s => s.SavedAtUtc)
            .Select(s => new DataExportSavedCourseDto(s.CourseId, s.Course != null ? s.Course.TitleEn : "", s.SavedAtUtc))
            .ToListAsync(ct);

        var goal = await dbContext.StudyGoals
            .AsNoTracking()
            .Where(g => g.StudentUserId == userId)
            .Select(g => (int?)g.DaysPerWeek)
            .FirstOrDefaultAsync(ct);

        var notices = await dbContext.UserNotices
            .AsNoTracking()
            .Where(n => n.RecipientUserId == userId)
            .OrderByDescending(n => n.CreatedAtUtc)
            .Select(n => new DataExportNoticeDto(n.Kind, n.TextEn, n.TextAr, n.LinkPath, n.CreatedAtUtc, n.ReadAtUtc))
            .ToListAsync(ct);

        var reports = await dbContext.ContentReports
            .AsNoTracking()
            .Where(r => r.ReporterUserId == userId)
            .OrderByDescending(r => r.ReportedAtUtc)
            .Select(r => new DataExportReportDto(r.Target.ToString(), r.TargetId, r.Reason.ToString(), r.Note, r.Status.ToString(), r.ReportedAtUtc))
            .ToListAsync(ct);

        // Matched by the account only, never by an address typed on the public form (someone else may have typed it).
        var messages = await dbContext.ContactMessages
            .AsNoTracking()
            .Where(m => m.SenderUserId == userId)
            .OrderByDescending(m => m.CreatedAtUtc)
            .Select(m => new DataExportMessageDto(m.Id, m.Topic.ToString(), m.Subject, m.Message, m.Status.ToString(), m.OrderId, m.CreatedAtUtc))
            .ToListAsync(ct);

        var messageIds = messages.Select(m => (Guid?)m.Id).ToList();
        var address = (currentUser.Email ?? string.Empty).Trim().ToLowerInvariant();
        var hasAddress = address.Length > 0;
        var staffEmails = await dbContext.OfficialEmails
            .AsNoTracking()
            .Where(e => !e.IsTest && (messageIds.Contains(e.ContactMessageId) || (hasAddress && e.ToEmail == address)))
            .OrderByDescending(e => e.CreatedAtUtc)
            .Select(e => new DataExportStaffEmailDto(e.Id, e.ContactMessageId, e.Subject, e.Body, e.CreatedAtUtc))
            .ToListAsync(ct);

        return new MyLearningDataExportDto(enrollments, notes, submissions)
        {
            SavedCourses = saved,
            WeeklyGoalDays = goal,
            Notices = notices,
            ReportsFiled = reports,
            Messages = messages,
            StaffEmails = staffEmails
        };
    }
}

public sealed class UpdateMyNameCommandValidator : AbstractValidator<UpdateMyNameCommand>
{
    public UpdateMyNameCommandValidator()
    {
        RuleFor(x => x.FullNameEn).NotEmpty().MaximumLength(150).PersonName();
        RuleFor(x => x.FullNameAr).NotEmpty().MaximumLength(150).PersonName();
    }
}

public sealed class GetClassroomAnnouncementsQueryValidator : AbstractValidator<GetClassroomAnnouncementsQuery>
{ public GetClassroomAnnouncementsQueryValidator() => RuleFor(x => x.CourseId).Id(); }

public sealed class GetAttachmentForDownloadQueryValidator : AbstractValidator<GetAttachmentForDownloadQuery>
{ public GetAttachmentForDownloadQueryValidator() => RuleFor(x => x.AttachmentId).Id(); }

public sealed class GetOrderReceiptQueryValidator : AbstractValidator<GetOrderReceiptQuery>
{ public GetOrderReceiptQueryValidator() => RuleFor(x => x.OrderId).Id(); }
