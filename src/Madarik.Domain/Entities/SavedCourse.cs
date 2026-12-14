using Madarik.Domain.Common;

namespace Madarik.Domain.Entities;

/// <summary>A course a student saved for later. Private to the account; removed for real, never soft-deleted.</summary>
public sealed class SavedCourse : BaseEntity, ICreationTimed, IHardDeletable
{
    /// <summary>The list holds at most this many courses.</summary>
    public const int MaxPerStudent = 100;

    public string StudentUserId { get; private set; } = string.Empty;
    public Guid CourseId { get; private set; }
    public Course? Course { get; private set; }
    public DateTime SavedAtUtc { get; private set; }

    private SavedCourse() { }

    public SavedCourse(string studentUserId, Guid courseId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(studentUserId);
        StudentUserId = studentUserId;
        CourseId = courseId;
    }

    public void StampCreated(DateTime nowUtc)
    {
        if (SavedAtUtc == default)
            SavedAtUtc = nowUtc;
    }
}
