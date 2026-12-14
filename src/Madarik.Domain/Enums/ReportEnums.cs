namespace Madarik.Domain.Enums;

/// <summary>What a report points at. Lesson questions keep their own report flag.</summary>
public enum ReportTarget
{
    BlogComment = 1,
    LoungeMessage = 2,
    /// <summary>A lesson whose video does not play: enrolled students only; the only action is Resolve.</summary>
    Lesson = 3
}

public enum ReportReason
{
    Spam = 1,
    Abusive = 2,
    OffTopic = 3,
    Other = 4,
    /// <summary>Lesson reports only, with <see cref="WrongVideo"/> and <see cref="Other"/>.</summary>
    DoesNotPlay = 5,
    WrongVideo = 6
}

public enum ReportStatus
{
    Open = 0,
    /// <summary>A moderator looked and kept the item.</summary>
    Dismissed = 1,
    /// <summary>A moderator hid the item.</summary>
    ContentHidden = 2,
    /// <summary>A lesson report closed by the instructor or an admin.</summary>
    Resolved = 3
}
