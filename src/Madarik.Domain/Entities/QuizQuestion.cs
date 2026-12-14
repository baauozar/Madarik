using Madarik.Domain.Common;

namespace Madarik.Domain.Entities;

public sealed class QuizQuestion : AuditableEntity
{
    public Guid CourseQuizId { get; private set; }
    public CourseQuiz? CourseQuiz { get; private set; }

    public string QuestionTextEn { get; private set; } = string.Empty;
    public string QuestionTextAr { get; private set; } = string.Empty;

    public string OptionA { get; private set; } = string.Empty;
    public string OptionB { get; private set; } = string.Empty;
    public string OptionC { get; private set; } = string.Empty;
    public string OptionD { get; private set; } = string.Empty;

    public int CorrectOptionIndex { get; private set; }
    public int DisplayOrder { get; private set; } = 1;

    private QuizQuestion() { } // EF Core

    public QuizQuestion(
        Guid courseQuizId,
        string questionTextEn,
        string questionTextAr,
        string optionA,
        string optionB,
        string optionC,
        string optionD,
        int correctOptionIndex,
        int displayOrder = 1)
    {
        CourseQuizId = courseQuizId;
        QuestionTextEn = questionTextEn?.Trim() ?? string.Empty;
        QuestionTextAr = questionTextAr?.Trim() ?? string.Empty;
        OptionA = optionA?.Trim() ?? string.Empty;
        OptionB = optionB?.Trim() ?? string.Empty;
        OptionC = optionC?.Trim() ?? string.Empty;
        OptionD = optionD?.Trim() ?? string.Empty;
        CorrectOptionIndex = Math.Clamp(correctOptionIndex, 0, 3);
        DisplayOrder = displayOrder;
    }

    public void Update(
        string questionTextEn, string questionTextAr,
        string optionA, string optionB, string optionC, string optionD,
        int correctOptionIndex)
    {
        QuestionTextEn = questionTextEn?.Trim() ?? string.Empty;
        QuestionTextAr = questionTextAr?.Trim() ?? string.Empty;
        OptionA = optionA?.Trim() ?? string.Empty;
        OptionB = optionB?.Trim() ?? string.Empty;
        OptionC = optionC?.Trim() ?? string.Empty;
        OptionD = optionD?.Trim() ?? string.Empty;
        CorrectOptionIndex = Math.Clamp(correctOptionIndex, 0, 3);
    }
}
