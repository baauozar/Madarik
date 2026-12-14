using Madarik.Domain.Common;

namespace Madarik.Domain.Entities;

public sealed class StudentLectureNote : AuditableEntity, IErasablePersonalData
{
    public Guid CourseLectureId { get; private set; }
    public CourseLecture? CourseLecture { get; private set; }

    public string StudentUserId { get; private set; } = string.Empty;
    public int VideoTimestampSeconds { get; private set; }
    public string NoteContent { get; private set; } = string.Empty;

    private StudentLectureNote() { }

    public StudentLectureNote(
        Guid courseLectureId,
        string studentUserId,
        int videoTimestampSeconds,
        string noteContent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(studentUserId);
        ArgumentException.ThrowIfNullOrWhiteSpace(noteContent);

        CourseLectureId = courseLectureId;
        StudentUserId = studentUserId.Trim();
        VideoTimestampSeconds = Math.Max(0, videoTimestampSeconds);
        NoteContent = noteContent.Trim();
    }

    public const int MaxContentLength = 2000;

    public void Rewrite(string noteContent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(noteContent);
        NoteContent = noteContent.Trim();
    }

    public string FormattedTimestamp =>
        Madarik.Domain.Common.ClockText.FromSeconds(VideoTimestampSeconds);

    public void ErasePersonalData(string tombstoneUserId)
    {
        StudentUserId = tombstoneUserId;
        NoteContent = string.Empty;
        MarkDeleted();
    }
}
