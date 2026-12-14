namespace Madarik.Domain.Enums;

/// <summary>
/// Where a contact message stands: New, then Replied after the first staff reply, then Closed by an admin.
/// The numbers are stored and the open-per-order index filters on them (<c>[Status] &lt; 2</c>), so they never change.
/// </summary>
public enum ContactMessageStatus
{
    New = 0,
    Replied = 1,
    Closed = 2
}

/// <summary>What a message is about. Other is 0, the value every message stored before topics existed has.</summary>
public enum ContactMessageTopic
{
    Other = 0,
    Refund = 1,
    CourseQuestion = 2
}
