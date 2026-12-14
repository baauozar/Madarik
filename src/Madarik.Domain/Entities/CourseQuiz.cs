using Madarik.Domain.Common;
using Madarik.Domain.Exceptions;

namespace Madarik.Domain.Entities;

public sealed class CourseQuiz : AuditableEntity
{
    public Guid CourseSectionId { get; private set; }
    public CourseSection? CourseSection { get; private set; }

    public string TitleEn { get; private set; } = string.Empty;
    public string TitleAr { get; private set; } = string.Empty;
    public int PassingScorePercentage { get; private set; } = 70;

    /// <summary>The longest wait between two attempts an instructor can set: one day.</summary>
    public const int MaxCooldownSeconds = 86400;

    /// <summary>Seconds a student waits between two attempts; null means the site-wide Classroom:QuizCooldownSeconds applies, 0 means no wait.</summary>
    public int? CooldownSeconds { get; private set; }

    public ICollection<QuizQuestion> Questions { get; private set; } = new List<QuizQuestion>();
    public ICollection<QuizAttempt> Attempts { get; private set; } = new List<QuizAttempt>();

    private CourseQuiz() { } // EF Core

    public CourseQuiz(
        Guid courseSectionId,
        string titleEn,
        string titleAr,
        int passingScorePercentage = 70)
    {
        CourseSectionId = courseSectionId;
        TitleEn = titleEn?.Trim() ?? string.Empty;
        TitleAr = titleAr?.Trim() ?? string.Empty;
        PassingScorePercentage = Math.Clamp(passingScorePercentage, 1, 100);
    }

    public void UpdateSettings(string titleEn, string titleAr, int passingScorePercentage, int? cooldownSeconds)
    {
        if (cooldownSeconds is < 0 or > MaxCooldownSeconds)
            throw new BusinessRuleException(
                $"The wait between attempts must be between 0 and {MaxCooldownSeconds} seconds.",
                $"يجب أن تكون مدة الانتظار بين المحاولات بين 0 و{MaxCooldownSeconds} ثانية.");

        TitleEn = titleEn?.Trim() ?? string.Empty;
        TitleAr = titleAr?.Trim() ?? string.Empty;
        PassingScorePercentage = Math.Clamp(passingScorePercentage, 1, 100);
        CooldownSeconds = cooldownSeconds;
    }

    public void AddQuestion(QuizQuestion question)
    {
        if (question is not null)
        {
            Questions.Add(question);
        }
    }
}
