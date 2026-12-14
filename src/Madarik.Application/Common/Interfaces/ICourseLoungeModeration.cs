namespace Madarik.Application.Common.Interfaces;

/// <summary>
/// Tells everyone in a course lounge that a moderator hid a message, so open pages
/// replace its text with "Hidden by a moderator" without a reload. History loaded later already carries the flag.
/// </summary>
public interface ICourseLoungeModeration
{
    /// <summary>The hub method the lounge page listens to; its argument is the message id.</summary>
    const string MessageHiddenMethod = "CourseChatMessageHidden";

    Task MessageHiddenAsync(Guid courseId, Guid messageId, CancellationToken ct = default);
}
