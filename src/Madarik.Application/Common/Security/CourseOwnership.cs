using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Common.Security;

/// <summary>
/// One rule for "who manages this course?": the admin or the owning instructor.
/// Every handler asks here, so the rule does not differ from one handler to another.
/// Course.InstructorProfile must be loaded (Include) before the call, otherwise anyone who is not an admin is refused.
/// </summary>
public static class CourseOwnership
{
    public static bool CanManageCourse(this ICurrentUser currentUser, Course? course)
        => course is not null && (currentUser.IsInRole(AppRoles.Admin) || IsOwnedBy(course, currentUser.UserId));

    /// <summary>
    /// The one comparison of a course's owner with an account: ordinal, and never true for an empty id or a course whose
    /// owner is unknown (InstructorProfile not loaded counts as not owned). Roles are the caller's decision.
    /// </summary>
    public static bool IsOwnedBy(Course? course, string? userId) => IsOwner(course?.InstructorProfile?.ApplicationUserId, userId);

    /// <summary>The same comparison for a read model that carries the owner's account id instead of the course.</summary>
    public static bool IsOwner(string? ownerUserId, string? userId)
        => !string.IsNullOrEmpty(userId) && string.Equals(ownerUserId, userId, StringComparison.Ordinal);

    /// <summary>
    /// The course's own instructor acting as a learner on it (an approved instructor keeps the Student role): enrolling in or
    /// reviewing their own course would inflate its counters and rating. Admins are never treated as the owner here.
    /// The callers answer "not found", the same as for a course the user cannot reach.
    /// </summary>
    public static async Task<bool> IsOwnCourseAsync(
        this IAppDbContext dbContext, ICurrentUser currentUser, string? userId, Guid courseId, CancellationToken ct)
    {
        if (currentUser.IsInRole(AppRoles.Admin) || string.IsNullOrEmpty(userId))
            return false;

        return await dbContext.Courses.AnyAsync(
            c => c.Id == courseId && c.InstructorProfile != null && c.InstructorProfile.ApplicationUserId == userId, ct);
    }

    /// <summary>
    /// Called before SaveChanges in every command that edits a course or its curriculum. Any such edit renews the course's EditVersion
    /// whatever its status (so an admin's open review page can no longer publish or reject what it did not show), and an edit by a
    /// non-admin to a published course also sends it back to "pending review".
    /// It loads the course by id (FindAsync returns the tracked copy if there is one) because some commands read it with AsNoTracking.
    /// </summary>
    public static async Task RequireReReviewIfInstructorEditAsync(
        this IAppDbContext dbContext, ICurrentUser currentUser, Guid courseId, CancellationToken ct)
    {
        var course = await dbContext.Courses.FindAsync([courseId], ct);
        if (course is null)
            return;

        course.CurriculumChanged();
        if (!currentUser.IsInRole(AppRoles.Admin))
            course.RequireReReviewAfterInstructorEdit();
    }
}
