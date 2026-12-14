using Madarik.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Classroom;

/// <summary>
/// Course completion policy: all lessons + passing every section quiz that has questions (by each quiz's PassingScorePercentage).
/// The certificate used to be issued as soon as the lessons were finished, even if the quiz score was 0%.
/// </summary>
internal static class CourseCompletionGate
{
    /// <summary>The ids of the quizzes (those with questions) of this course.</summary>
    public static async Task<List<Guid>> GetGradedQuizIdsAsync(IAppDbContext dbContext, Guid courseId, CancellationToken ct)
        => await dbContext.CourseQuizzes
            .AsNoTracking()
            .Where(q => q.CourseSection != null && q.CourseSection.CourseId == courseId && q.Questions.Any())
            .Select(q => q.Id)
            .ToListAsync(ct);

    public static async Task<bool> AllQuizzesPassedAsync(IAppDbContext dbContext, Guid courseId, string studentUserId, CancellationToken ct)
    {
        var quizIds = await GetGradedQuizIdsAsync(dbContext, courseId, ct);
        if (quizIds.Count == 0)
            return true;

        var passed = await dbContext.QuizAttempts
            .AsNoTracking()
            .Where(a => a.StudentUserId == studentUserId && a.IsPassed && quizIds.Contains(a.CourseQuizId))
            .Select(a => a.CourseQuizId)
            .Distinct()
            .CountAsync(ct);

        return passed >= quizIds.Count;
    }
}
