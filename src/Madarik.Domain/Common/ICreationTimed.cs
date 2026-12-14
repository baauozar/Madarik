namespace Madarik.Domain.Common;

/// <summary>
/// An entity with an "event" time equal to the moment it is created (enrolment, lesson completion, project submission, post publishing, audit row, outbox message).
/// The Domain does not read the clock itself: AuditAndOutboxInterceptor calls <see cref="StampCreated"/> on save with the TimeProvider time
/// it was given, so tests control the time and the value is the same on every server. A value set explicitly (demo data, import) is not replaced.
/// </summary>
public interface ICreationTimed
{
    void StampCreated(DateTime nowUtc);
}
