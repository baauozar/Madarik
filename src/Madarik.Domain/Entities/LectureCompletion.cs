using Madarik.Domain.Common;

namespace Madarik.Domain.Entities;

public sealed class LectureCompletion : AuditableEntity, ICreationTimed
{
    public Guid EnrollmentId { get; private set; }
    public Enrollment? Enrollment { get; private set; }

    public Guid CourseLectureId { get; private set; }
    public CourseLecture? CourseLecture { get; private set; }

    public DateTime CompletedAtUtc { get; private set; }
    public int LastWatchedSecond { get; private set; }

    private LectureCompletion() { }

    public LectureCompletion(Guid enrollmentId, Guid courseLectureId, int lastWatchedSecond = 0)
    {
        EnrollmentId = enrollmentId;
        CourseLectureId = courseLectureId;
        LastWatchedSecond = Math.Max(0, lastWatchedSecond);
    }

    public void StampCreated(DateTime nowUtc)
    {
        if (CompletedAtUtc == default)
            CompletedAtUtc = nowUtc;
    }

    public void UpdateWatchPosition(int seconds)
    {
        LastWatchedSecond = Math.Max(LastWatchedSecond, seconds);
    }
}
