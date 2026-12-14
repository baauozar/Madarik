using Madarik.Domain.Enums;

namespace Madarik.WebUI.Helpers;

/// <summary>The resource keys of a message's topic and status, one place for every view.</summary>
public static class ContactMessageLabels
{
    public static string TopicKey(ContactMessageTopic topic) => topic switch
    {
        ContactMessageTopic.Refund => "Message_Topic_Refund",
        ContactMessageTopic.CourseQuestion => "Message_Topic_Course",
        _ => "Message_Topic_Other"
    };

    public static string StatusKey(ContactMessageStatus status) => status switch
    {
        ContactMessageStatus.Replied => "Message_Status_Replied",
        ContactMessageStatus.Closed => "Message_Status_Closed",
        _ => "Message_Status_New"
    };
}
