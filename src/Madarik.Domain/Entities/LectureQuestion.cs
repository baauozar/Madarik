using Madarik.Domain.Common;

namespace Madarik.Domain.Entities;

public sealed class LectureQuestion : AuditableEntity, IErasablePersonalData
{
    public Guid CourseLectureId { get; private set; }
    public CourseLecture? CourseLecture { get; private set; }

    public string AuthorUserId { get; private set; } = string.Empty;
    public string AuthorName { get; private set; } = string.Empty;
    public int VideoTimestampSeconds { get; private set; }
    public string QuestionText { get; private set; } = string.Empty;
    public bool IsResolved { get; private set; }
    public bool IsReported { get; private set; }
    public bool IsHidden { get; private set; }

    private readonly List<LectureAnswer> _answers = new();
    public IReadOnlyCollection<LectureAnswer> Answers => _answers.AsReadOnly();

    private LectureQuestion() { }

    public LectureQuestion(
        Guid courseLectureId,
        string authorUserId,
        string authorName,
        int videoTimestampSeconds,
        string questionText)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(authorUserId);
        ArgumentException.ThrowIfNullOrWhiteSpace(authorName);
        ArgumentException.ThrowIfNullOrWhiteSpace(questionText);

        CourseLectureId = courseLectureId;
        AuthorUserId = authorUserId.Trim();
        AuthorName = authorName.Trim();
        VideoTimestampSeconds = Math.Max(0, videoTimestampSeconds);
        QuestionText = questionText.Trim();
        IsResolved = false;
        IsReported = false;
        IsHidden = false;
    }

    public void MarkResolved() => IsResolved = true;
    public void Report() => IsReported = true;
    public void Hide() => IsHidden = true;
    public void Restore()
    {
        IsHidden = false;
        IsReported = false;
    }

    public string FormattedTimestamp =>
        Madarik.Domain.Common.ClockText.FromSeconds(VideoTimestampSeconds);

    public void ErasePersonalData(string tombstoneUserId)
    {
        AuthorUserId = tombstoneUserId;
        AuthorName = ErasedPerson.Name;
    }
}
