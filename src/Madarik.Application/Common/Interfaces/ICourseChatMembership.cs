namespace Madarik.Application.Common.Interfaces;

/// <summary>
/// Removes a user's live connections from a course lounge (for example after a refund). Hub access is checked when a
/// connection joins, so without this a refunded student kept receiving the course's messages until they disconnected.
/// </summary>
public interface ICourseChatMembership
{
    Task RemoveUserFromCourseAsync(string userId, Guid courseId, CancellationToken ct = default);
}
