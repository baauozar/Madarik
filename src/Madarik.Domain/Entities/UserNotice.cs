using Madarik.Domain.Common;

namespace Madarik.Domain.Entities;

/// <summary>
/// A stored notice in a user's inbox: the same two texts as the live toast, the page it concerns, and when it
/// was read. Deleted for real after <see cref="RetentionDays"/> days and with the account.
/// </summary>
public sealed class UserNotice : BaseEntity, ICreationTimed, IHardDeletable
{
    public const int RetentionDays = 90;
    public const int MaxTextLength = 400;
    public const int MaxLinkLength = 500;

    public string RecipientUserId { get; private set; } = string.Empty;
    /// <summary>The live event type (QuestionAnswered, ProjectReviewed, ...), for an icon.</summary>
    public string Kind { get; private set; } = string.Empty;
    public string TextEn { get; private set; } = string.Empty;
    public string TextAr { get; private set; } = string.Empty;
    /// <summary>A site-relative path, or null when the notice opens the dashboard.</summary>
    public string? LinkPath { get; private set; }
    /// <summary>The course the link points into: when it is gone, the notice opens the dashboard instead.</summary>
    public Guid? CourseId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? ReadAtUtc { get; private set; }

    private UserNotice() { }

    public UserNotice(string recipientUserId, string kind, string textEn, string textAr, string? linkPath, Guid? courseId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recipientUserId);
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        RecipientUserId = recipientUserId;
        Kind = kind;
        TextEn = Cut(textEn);
        TextAr = Cut(textAr);
        LinkPath = linkPath is { Length: > 0 and <= MaxLinkLength } && linkPath.StartsWith('/') && !linkPath.StartsWith("//", StringComparison.Ordinal)
            ? linkPath
            : null;
        CourseId = courseId;
    }

    public bool IsRead => ReadAtUtc is not null;

    public void MarkRead(DateTime nowUtc) => ReadAtUtc ??= nowUtc;

    public void StampCreated(DateTime nowUtc)
    {
        if (CreatedAtUtc == default)
            CreatedAtUtc = nowUtc;
    }

    private static string Cut(string text) => text.Length <= MaxTextLength ? text : text[..MaxTextLength];
}
