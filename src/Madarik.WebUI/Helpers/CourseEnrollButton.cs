using System.Security.Claims;
using Madarik.Domain.Constants;
using Madarik.Domain.Enums;

namespace Madarik.WebUI.Helpers;

/// <summary>When the enroll button appears on the course page (Views/Courses/Details.cshtml).</summary>
public static class CourseEnrollButton
{
    /// <summary>An unpublished course is opened only by its owner and the admin (GetCourseDetailsQuery), and checkout rejects it: a preview with no button.</summary>
    public static bool IsPreview(CourseStatus status) => status != CourseStatus.Published;

    /// <summary>
    /// Visitor, student and admin only: an instructor account without the student role would pay and then be redirected to /student, which it cannot open.
    /// </summary>
    public static bool IsShown(CourseStatus status, ClaimsPrincipal user)
    {
        if (IsPreview(status))
            return false;

        return user.Identity?.IsAuthenticated != true ||
               user.IsInRole(AppRoles.Student) ||
               user.IsInRole(AppRoles.Admin);
    }
}
