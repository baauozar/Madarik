using Madarik.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Courses.Commands.Curriculum;

/// <summary>
/// The course length shown on the card, the course page, the builder and the JSON-LD comes from the lessons, never from
/// a typed number (the two used to disagree). Every command that adds, edits or deletes a lesson or a section calls this
/// after its own save.
/// </summary>
public static class CourseDurationRefresh
{
    public static async Task RefreshCourseDurationAsync(this IAppDbContext dbContext, Guid courseId, CancellationToken ct)
    {
        var durations = await dbContext.CourseLectures
            .AsNoTracking()
            .Where(l => l.CourseSection != null && l.CourseSection.CourseId == courseId)
            .Select(l => l.DurationFormatted)
            .ToListAsync(ct);

        var course = await dbContext.Courses.FindAsync([courseId], ct);
        if (course is not null && course.SetDurationFromLessons(durations))
            await dbContext.SaveChangesAsync(ct);
    }
}
