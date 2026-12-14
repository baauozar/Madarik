using Madarik.Domain.Common;

namespace Madarik.Domain.Entities;

public sealed class QuizAttempt : AuditableEntity, IErasablePersonalData
{
    public Guid CourseQuizId { get; private set; }
    public CourseQuiz? CourseQuiz { get; private set; }
    public string StudentUserId { get; private set; } = string.Empty;
    public int ScorePercentage { get; private set; }
    public bool IsPassed { get; private set; }
    public DateTime AttemptedAtUtc { get; private set; }

    private QuizAttempt() { }

    /// <param name="attemptedAtUtc">From the TimeProvider that the handler uses to compare the waiting period.</param>
    public QuizAttempt(Guid courseQuizId, string studentUserId, int scorePercentage, bool isPassed, DateTime attemptedAtUtc)
    {
        CourseQuizId = courseQuizId;
        StudentUserId = studentUserId.Trim();
        ScorePercentage = Math.Clamp(scorePercentage, 0, 100);
        IsPassed = isPassed;
        AttemptedAtUtc = attemptedAtUtc;
    }

    public void ErasePersonalData(string tombstoneUserId) => StudentUserId = tombstoneUserId;
}
