using Madarik.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Courses;

/// <summary>
/// Recalculates the stored statistics after a review is added or deleted: the course's review count and the instructor's average rating.
/// It saves the changes itself.
/// </summary>
public static class CourseReviewStats
{
    public static async Task RecalculateAsync(IAppDbContext dbContext, Guid courseId, CancellationToken ct)
    {
        var course = await dbContext.Courses.FirstOrDefaultAsync(c => c.Id == courseId, ct);
        if (course is null)
            return;

        course.SetReviewsCount(await dbContext.CourseReviews.CountAsync(r => r.CourseId == courseId, ct));

        var instructorId = course.InstructorProfileId;
        var instructor = await dbContext.InstructorProfiles.FirstOrDefaultAsync(i => i.Id == instructorId, ct);
        var ratings = dbContext.CourseReviews.Where(r => r.Course != null && r.Course.InstructorProfileId == instructorId);
        if (instructor is not null)
        {
            instructor.UpdateAverageRating(await ratings.AnyAsync(ct)
                ? (decimal)await ratings.AverageAsync(r => (double)r.Rating, ct)
                : 0m);
        }

        await dbContext.SaveChangesAsync(ct);
    }
}
