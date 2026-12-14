using Madarik.Domain.Common;

namespace Madarik.Domain.Entities;

public sealed class LectureAnswer : AuditableEntity, IErasablePersonalData
{
    public Guid LectureQuestionId { get; private set; }
    public LectureQuestion? LectureQuestion { get; private set; }

    public string AuthorUserId { get; private set; } = string.Empty;
    public string AuthorName { get; private set; } = string.Empty;
    public bool IsInstructorReply { get; private set; }
    public string AnswerText { get; private set; } = string.Empty;

    private LectureAnswer() { }

    public LectureAnswer(
        Guid lectureQuestionId,
        string authorUserId,
        string authorName,
        bool isInstructorReply,
        string answerText)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(authorUserId);
        ArgumentException.ThrowIfNullOrWhiteSpace(authorName);
        ArgumentException.ThrowIfNullOrWhiteSpace(answerText);

        LectureQuestionId = lectureQuestionId;
        AuthorUserId = authorUserId.Trim();
        AuthorName = authorName.Trim();
        IsInstructorReply = isInstructorReply;
        AnswerText = answerText.Trim();
    }

    public void ErasePersonalData(string tombstoneUserId)
    {
        AuthorUserId = tombstoneUserId;
        AuthorName = ErasedPerson.Name;
    }
}
