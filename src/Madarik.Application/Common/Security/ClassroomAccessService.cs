using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Common.Security;

/// <param name="accounts">
/// Owning a course through an instructor profile counts only while the account still holds the Instructor role: an
/// admin who removes the role leaves the profile (and its courses) in place. Always registered in the site; a test that
/// leaves it out falls back to the caller's role claims.
/// </param>
public sealed class ClassroomAccessService(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IIdentityAccountAdminService? accounts = null) : IClassroomAccess
{
    /// <summary>The course owner keeps instructor powers only while the account still holds the Instructor role.</summary>
    private async Task<bool> StillInstructorAsync(string userId, CancellationToken ct)
        => accounts is not null
            ? await accounts.IsInRoleAsync(userId, AppRoles.Instructor, ct)
            : string.Equals(currentUser.UserId, userId, StringComparison.Ordinal) && currentUser.IsInRole(AppRoles.Instructor);

    public async Task<Enrollment> EnsureEnrolledByCourseAsync(string userId, Guid courseId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId) || courseId == Guid.Empty)
            throw new NotFoundException(nameof(Enrollment), courseId);

        var enrollment = await dbContext.Enrollments
            .Include(e => e.Course)
                .ThenInclude(c => c!.InstructorProfile)
            .Include(e => e.CompletedLectures)
            .FirstOrDefaultAsync(e => e.CourseId == courseId && e.StudentUserId == userId, ct);

        if (enrollment is null)
            throw new NotFoundException(nameof(Enrollment), courseId);

        return enrollment;
    }

    public async Task<Enrollment> EnsureEnrolledByEnrollmentAsync(
        string userId,
        Guid enrollmentId,
        Guid? expectedLectureId = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId) || enrollmentId == Guid.Empty)
            throw new NotFoundException(nameof(Enrollment), enrollmentId);

        var enrollment = await dbContext.Enrollments
            .Include(e => e.Course)
                .ThenInclude(c => c!.InstructorProfile)
            .Include(e => e.CompletedLectures)
            .FirstOrDefaultAsync(e => e.Id == enrollmentId && e.StudentUserId == userId, ct);

        if (enrollment is null || enrollment.Course is null)
            throw new NotFoundException(nameof(Enrollment), enrollmentId);

        if (expectedLectureId.HasValue)
        {
            if (expectedLectureId.Value == Guid.Empty)
                throw new NotFoundException(nameof(CourseLecture), expectedLectureId.Value);

            bool belongsToCourse = await dbContext.CourseLectures
                .AsNoTracking()
                .AnyAsync(l => l.Id == expectedLectureId.Value &&
                               l.CourseSection != null &&
                               l.CourseSection.CourseId == enrollment.CourseId, ct);

            if (!belongsToCourse)
                throw new NotFoundException(nameof(CourseLecture), expectedLectureId.Value);
        }

        return enrollment;
    }

    public async Task<Enrollment> EnsureEnrolledByLectureAsync(string userId, Guid lectureId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId) || lectureId == Guid.Empty)
            throw new NotFoundException(nameof(CourseLecture), lectureId);

        var courseId = await dbContext.CourseLectures
            .AsNoTracking()
            .Where(l => l.Id == lectureId && l.CourseSection != null)
            .Select(l => (Guid?)l.CourseSection!.CourseId)
            .FirstOrDefaultAsync(ct);

        if (!courseId.HasValue)
            throw new NotFoundException(nameof(CourseLecture), lectureId);

        return await EnsureEnrolledByCourseAsync(userId, courseId.Value, ct);
    }

    public async Task<Enrollment> EnsureEnrolledByQuizAsync(string userId, Guid quizId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId) || quizId == Guid.Empty)
            throw new NotFoundException(nameof(CourseQuiz), quizId);

        var courseId = await dbContext.CourseQuizzes
            .AsNoTracking()
            .Where(q => q.Id == quizId && q.CourseSection != null)
            .Select(q => (Guid?)q.CourseSection!.CourseId)
            .FirstOrDefaultAsync(ct);

        if (!courseId.HasValue)
            throw new NotFoundException(nameof(CourseQuiz), quizId);

        return await EnsureEnrolledByCourseAsync(userId, courseId.Value, ct);
    }

    public async Task<Enrollment> EnsureEnrolledByQuestionAsync(string userId, Guid questionId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId) || questionId == Guid.Empty)
            throw new NotFoundException(nameof(LectureQuestion), questionId);

        var courseId = await dbContext.LectureQuestions
            .AsNoTracking()
            .Where(q => q.Id == questionId && q.CourseLecture != null && q.CourseLecture.CourseSection != null)
            .Select(q => (Guid?)q.CourseLecture!.CourseSection!.CourseId)
            .FirstOrDefaultAsync(ct);

        if (!courseId.HasValue)
            throw new NotFoundException(nameof(LectureQuestion), questionId);

        return await EnsureEnrolledByCourseAsync(userId, courseId.Value, ct);
    }

    public async Task<ClassroomAccessContext> EnsureParticipantByQuestionAsync(
        string userId,
        Guid questionId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId) || questionId == Guid.Empty)
            throw new NotFoundException(nameof(LectureQuestion), questionId);

        var questionInfo = await dbContext.LectureQuestions
            .AsNoTracking()
            .Where(q => q.Id == questionId &&
                        q.CourseLecture != null &&
                        q.CourseLecture.CourseSection != null &&
                        q.CourseLecture.CourseSection.Course != null)
            .Select(q => new
            {
                CourseId = q.CourseLecture!.CourseSection!.CourseId,
                InstructorAppUserId = q.CourseLecture!.CourseSection!.Course!.InstructorProfile != null
                    ? q.CourseLecture.CourseSection.Course.InstructorProfile.ApplicationUserId
                    : null
            })
            .FirstOrDefaultAsync(ct);

        if (questionInfo is null)
            throw new NotFoundException(nameof(LectureQuestion), questionId);

        bool isAdmin = currentUser.IsAdmin || currentUser.IsInRole(AppRoles.Admin);
        bool isThatCourseInstructor = !isAdmin &&
                                      !string.IsNullOrWhiteSpace(questionInfo.InstructorAppUserId) &&
                                      string.Equals(questionInfo.InstructorAppUserId, userId, StringComparison.Ordinal) &&
                                      await StillInstructorAsync(userId, ct);

        if (isAdmin || isThatCourseInstructor)
        {
            return new ClassroomAccessContext(
                questionInfo.CourseId,
                EnrollmentId: null,
                questionInfo.InstructorAppUserId,
                IsCourseInstructorOrAdmin: true);
        }

        var enrollment = await dbContext.Enrollments
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.CourseId == questionInfo.CourseId && e.StudentUserId == userId, ct);

        if (enrollment is null)
            throw new NotFoundException(nameof(LectureQuestion), questionId);

        return new ClassroomAccessContext(
            questionInfo.CourseId,
            enrollment.Id,
            questionInfo.InstructorAppUserId,
            IsCourseInstructorOrAdmin: false);
    }

    public async Task EnsureCourseInstructorAsync(string userId, Guid courseId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId) || courseId == Guid.Empty)
            throw new NotFoundException(nameof(Course), courseId);

        var courseInfo = await dbContext.Courses
            .AsNoTracking()
            .Where(c => c.Id == courseId)
            .Select(c => new
            {
                c.Id,
                InstructorAppUserId = c.InstructorProfile != null ? c.InstructorProfile.ApplicationUserId : null
            })
            .FirstOrDefaultAsync(ct);

        if (courseInfo is null)
            throw new NotFoundException(nameof(Course), courseId);

        if (currentUser.IsAdmin || currentUser.IsInRole(AppRoles.Admin))
            return;

        if (string.IsNullOrWhiteSpace(courseInfo.InstructorAppUserId) ||
            !string.Equals(courseInfo.InstructorAppUserId, userId, StringComparison.Ordinal) ||
            !await StillInstructorAsync(userId, ct))
        {
            throw new NotFoundException(nameof(Course), courseId);
        }
    }

    public Task<bool> CanModerateCourseAsync(string userId, Guid courseId, CancellationToken ct = default)
        => CanModerateCourseAsync(userId, currentUser.IsAdmin || currentUser.IsInRole(AppRoles.Admin), courseId, ct);

    public async Task<bool> CanModerateCourseAsync(string userId, bool isAdmin, Guid courseId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId) || courseId == Guid.Empty)
            return false;

        if (isAdmin)
            return true;

        return await dbContext.Courses
                   .AsNoTracking()
                   .AnyAsync(c =>
                       c.Id == courseId &&
                       c.InstructorProfile != null &&
                       c.InstructorProfile.ApplicationUserId == userId,
                       ct)
               && await StillInstructorAsync(userId, ct);
    }

    public Task<bool> CanAccessClassroomAsync(string userId, Guid courseId, CancellationToken ct = default)
        => CanAccessClassroomAsync(userId, currentUser.IsAdmin || currentUser.IsInRole(AppRoles.Admin), courseId, ct);

    public async Task<bool> CanAccessClassroomAsync(string userId, bool isAdmin, Guid courseId, CancellationToken ct = default)
    {
        if (await CanModerateCourseAsync(userId, isAdmin, courseId, ct))
            return true;

        return await dbContext.Enrollments
            .AsNoTracking()
            .AnyAsync(e => e.StudentUserId == userId && e.CourseId == courseId && !e.IsDeleted, ct);
    }
}
