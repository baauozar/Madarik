using System.Globalization;
using Madarik.Application.Common.Diagnostics;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Domain.Entities;
using Madarik.Domain.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Madarik.Application.Features.Classroom;

/// <param name="LecturesDone">Finished all the course's lessons (the certificate may be waiting on the quizzes).</param>
public sealed record ProgressOutcome(int ProgressPercentage, bool IsCompleted, bool NewlyCompleted, bool LecturesDone);

/// <summary>
/// The only place that computes a learner's progress and issues the certificate and its email. The logic used to be written in lesson completion,
/// quiz passing, and recalculation after a curriculum edit, in three different ways of rounding, verification link and language,
/// and the recalculation did not send an email at all.
/// The percentage: Floor(existing completed lessons x 100 / all lessons) in <see cref="Enrollment.RecalculateProgress"/>.
/// The verification link comes from App:PublicBaseUrl; the email's language is the student's saved one (else the current
/// request's), and an English email's link carries ?culture=en. It does not save: the caller calls SaveChanges.
/// </summary>
public sealed class CourseCompletionService(
    IAppDbContext dbContext,
    IUserDirectory userDirectory,
    IOptions<AppOptions> appOptions,
    TimeProvider clock)
{
    /// <summary>Recalculates one tracked enrollment. <paramref name="studentEmail"/> is read from the directory if not passed.</summary>
    public async Task<ProgressOutcome> RefreshAsync(Enrollment enrollment, CancellationToken ct, string? studentEmail = null)
    {
        var totalLectures = await CountLecturesAsync(enrollment.CourseId, ct);
        var doneLectures = await dbContext.LectureCompletions
            .AsNoTracking()
            .Where(lc => lc.EnrollmentId == enrollment.Id &&
                         lc.CourseLecture != null &&
                         lc.CourseLecture.CourseSection != null &&
                         lc.CourseLecture.CourseSection.CourseId == enrollment.CourseId)
            .Select(lc => lc.CourseLectureId)
            .Distinct()
            .CountAsync(ct);

        var lecturesDone = totalLectures > 0 && doneLectures >= totalLectures;
        var quizzesPassed = !lecturesDone || enrollment.IsCompleted ||
                            await CourseCompletionGate.AllQuizzesPassedAsync(dbContext, enrollment.CourseId, enrollment.StudentUserId, ct);

        var newlyCompleted = enrollment.RecalculateProgress(totalLectures, doneLectures, clock.GetUtcNow().UtcDateTime, quizzesPassed);
        if (newlyCompleted)
            await QueueCertificateEmailAsync(enrollment, studentEmail, ct);

        return new ProgressOutcome(enrollment.ProgressPercentage, enrollment.IsCompleted, newlyCompleted, lecturesDone);
    }

    /// <summary>
    /// After the number of the course's lessons changes: recalculates all learners who have not graduated, and saves.
    /// Graduates' percentages do not change, to keep verified certificates stable.
    /// </summary>
    public async Task RecalculateCourseAsync(Guid courseId, CancellationToken ct)
    {
        var totalLectures = await CountLecturesAsync(courseId, ct);
        if (totalLectures == 0)
            return;

        var activeEnrollments = await dbContext.Enrollments
            .Include(e => e.Course)
            .Where(e => e.CourseId == courseId && !e.IsCompleted)
            .ToListAsync(ct);
        if (activeEnrollments.Count == 0)
            return;

        var enrollmentIds = activeEnrollments.Select(e => e.Id).ToList();

        // Only existing lesson completions: the completion record of a deleted lesson used to be counted, so a student reached 100% without finishing.
        var completedByEnrollment = await dbContext.LectureCompletions
            .AsNoTracking()
            .Where(lc => enrollmentIds.Contains(lc.EnrollmentId) &&
                         lc.CourseLecture != null &&
                         lc.CourseLecture.CourseSection != null &&
                         lc.CourseLecture.CourseSection.CourseId == courseId)
            .Select(lc => new { lc.EnrollmentId, lc.CourseLectureId })
            .Distinct()
            .GroupBy(x => x.EnrollmentId)
            .Select(g => new { EnrollmentId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.EnrollmentId, x => x.Count, ct);

        // The passed quizzes of all students in one query instead of two queries per enrollment.
        var quizIds = await CourseCompletionGate.GetGradedQuizIdsAsync(dbContext, courseId, ct);
        var studentIds = activeEnrollments.Select(e => e.StudentUserId).Distinct().ToList();
        var passedByStudent = quizIds.Count == 0
            ? new Dictionary<string, int>()
            : await dbContext.QuizAttempts
                .AsNoTracking()
                .Where(a => a.IsPassed && quizIds.Contains(a.CourseQuizId) && studentIds.Contains(a.StudentUserId))
                .Select(a => new { a.StudentUserId, a.CourseQuizId })
                .Distinct()
                .GroupBy(x => x.StudentUserId)
                .Select(g => new { StudentUserId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.StudentUserId, x => x.Count, ct);

        foreach (var enrollment in activeEnrollments)
        {
            var quizzesPassed = quizIds.Count == 0 ||
                                passedByStudent.GetValueOrDefault(enrollment.StudentUserId) >= quizIds.Count;
            if (enrollment.RecalculateProgress(totalLectures, completedByEnrollment.GetValueOrDefault(enrollment.Id), clock.GetUtcNow().UtcDateTime, quizzesPassed))
                await QueueCertificateEmailAsync(enrollment, studentEmail: null, ct);
        }

        await dbContext.SaveChangesAsync(ct);
    }

    private Task<int> CountLecturesAsync(Guid courseId, CancellationToken ct)
        => dbContext.CourseLectures
            .AsNoTracking()
            .CountAsync(l => l.CourseSection != null && l.CourseSection.CourseId == courseId, ct);

    private async Task QueueCertificateEmailAsync(Enrollment enrollment, string? studentEmail, CancellationToken ct)
    {
        MadarikDiagnostics.CoursesCompleted.Add(1);

        var course = enrollment.Course ?? await dbContext.Courses.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == enrollment.CourseId, ct);
        if (course is null)
            return;

        // The inbox keeps it too, in the same save as the completion. No course id: the certificate stays valid if
        // the course is archived later, so the notice keeps opening the certificates page.
        Notices.NoticeInbox.Add(dbContext, enrollment.StudentUserId, "CertificateReady",
            $"Your certificate for \"{course.TitleEn}\" is ready.",
            $"شهادتك في دورة «{course.TitleAr}» جاهزة.",
            "/student/certificates", courseId: null);

        var email = string.IsNullOrWhiteSpace(studentEmail)
            ? await userDirectory.GetEmailAsync(enrollment.StudentUserId, ct)
            : studentEmail;
        if (string.IsNullOrWhiteSpace(email))
            return;

        // The student's saved language: completion may happen because the instructor edited the curriculum, so the current request's language is the instructor's.
        var isArabic = await userDirectory.PrefersArabicAsync(email, ct) ?? CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft;
        // The email link opens the page in the email's language; the PDF and its QR code keep the bare /verify address.
        var verifyUrl = appOptions.Value.BuildAbsoluteUrl($"/verify/{enrollment.CertificateVerificationCode}", isArabic);
        await dbContext.OutboxMessages.AddAsync(EmailTemplates.BuildCourseCompletedCertificateEmail(
            email, isArabic ? enrollment.StudentDisplayNameAr : enrollment.StudentDisplayNameEn,
            isArabic ? course.TitleAr : course.TitleEn, verifyUrl, isArabic), ct);
    }
}
