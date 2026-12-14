using Madarik.Domain.Common;

namespace Madarik.Domain.Entities;

public sealed class CourseChatRoomMessage : AuditableEntity, IErasablePersonalData
{
    public Guid CourseId { get; private set; }
    public Course? Course { get; private set; }

    public string SenderUserId { get; private set; } = string.Empty;
    public string SenderName { get; private set; } = string.Empty;
    public string MessageText { get; private set; } = string.Empty;
    public bool IsInstructorMessage { get; private set; }
    /// <summary>Hidden after a report: the row stays, readers see "Hidden by a moderator" instead of the text.</summary>
    public bool IsHiddenByModerator { get; private set; }

    private CourseChatRoomMessage() { }

    public CourseChatRoomMessage(
        Guid courseId,
        string senderUserId,
        string senderName,
        string messageText,
        bool isInstructorMessage)
    {
        CourseId = courseId;
        SenderUserId = senderUserId;
        SenderName = senderName.Trim();
        MessageText = messageText.Trim();
        IsInstructorMessage = isInstructorMessage;
    }

    public void HideByModerator() => IsHiddenByModerator = true;

    public void ErasePersonalData(string tombstoneUserId)
    {
        SenderUserId = tombstoneUserId;
        SenderName = ErasedPerson.Name;
    }
}
