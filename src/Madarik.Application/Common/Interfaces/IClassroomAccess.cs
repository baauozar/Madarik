using Madarik.Domain.Entities;

namespace Madarik.Application.Common.Interfaces;

public sealed record ClassroomAccessContext(
    Guid CourseId,
    Guid? EnrollmentId,
    string? InstructorApplicationUserId,
    bool IsCourseInstructorOrAdmin);

public interface IClassroomAccess
{
    Task<Enrollment> EnsureEnrolledByCourseAsync(string userId, Guid courseId, CancellationToken ct = default);
    Task<Enrollment> EnsureEnrolledByEnrollmentAsync(string userId, Guid enrollmentId, Guid? expectedLectureId = null, CancellationToken ct = default);
    Task<Enrollment> EnsureEnrolledByLectureAsync(string userId, Guid lectureId, CancellationToken ct = default);
    Task<Enrollment> EnsureEnrolledByQuizAsync(string userId, Guid quizId, CancellationToken ct = default);
    Task<Enrollment> EnsureEnrolledByQuestionAsync(string userId, Guid questionId, CancellationToken ct = default);

    Task<ClassroomAccessContext> EnsureParticipantByQuestionAsync(string userId, Guid questionId, CancellationToken ct = default);

    /// <summary>
    /// Checks whether the user is the instructor who owns the course, or a system admin.
    /// </summary>
    Task<bool> CanModerateCourseAsync(string userId, Guid courseId, CancellationToken ct = default);

    /// <summary>
    /// Throws NotFoundException when the user is not the course's instructor or an admin (cross-user access is reported as
    /// not found, never as forbidden).
    /// </summary>
    Task EnsureCourseInstructorAsync(string userId, Guid courseId, CancellationToken ct = default);

    /// <summary>
    /// Checks whether the student is actively enrolled in the course (or is the course instructor / an admin).
    /// </summary>
    Task<bool> CanAccessClassroomAsync(string userId, Guid courseId, CancellationToken ct = default);

    /// <summary>
    /// The same checks for a caller that holds the user's principal itself (a SignalR hub): the admin flag comes from that
    /// principal, never from the HTTP-context accessor, which can be empty or belong to another request during a
    /// long-polling invocation.
    /// </summary>
    Task<bool> CanModerateCourseAsync(string userId, bool isAdmin, Guid courseId, CancellationToken ct = default);

    /// <inheritdoc cref="CanModerateCourseAsync(string, bool, Guid, CancellationToken)"/>
    Task<bool> CanAccessClassroomAsync(string userId, bool isAdmin, Guid courseId, CancellationToken ct = default);
}
