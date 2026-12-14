using Madarik.Domain.Common;

namespace Madarik.Domain.Entities;

public sealed class BlogComment : AuditableEntity, IErasablePersonalData
{
    public Guid BlogPostId { get; private set; }
    public BlogPost? BlogPost { get; private set; }
    public Guid? ParentCommentId { get; private set; }
    public BlogComment? ParentComment { get; private set; }

    public string AuthorName { get; private set; } = string.Empty;
    public string AuthorEmail { get; private set; } = string.Empty;
    /// <summary>null = the initial-letter avatar.</summary>
    public string? AvatarUrl { get; private set; }
    public string Message { get; private set; } = string.Empty;
    public bool IsApproved { get; private set; }
    /// <summary>Hidden after a report: the row stays, readers see "Hidden by a moderator" instead of the text.</summary>
    public bool IsHiddenByModerator { get; private set; }

    private readonly List<BlogComment> _replies = new();
    public IReadOnlyCollection<BlogComment> Replies => _replies.AsReadOnly();

    private BlogComment() { }

    public BlogComment(
        Guid blogPostId,
        string authorName,
        string authorEmail,
        string message,
        Guid? parentCommentId = null,
        bool isApproved = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(authorName);
        ArgumentException.ThrowIfNullOrWhiteSpace(authorEmail);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        BlogPostId = blogPostId;
        AuthorName = authorName.Trim();
        AuthorEmail = authorEmail.Trim();
        Message = message.Trim();
        ParentCommentId = parentCommentId;
        IsApproved = isApproved;
    }

    public void Approve() => IsApproved = true;

    public void HideByModerator() => IsHiddenByModerator = true;

    /// <summary>Matched by the email of the deleted account (comments have no user id).</summary>
    public void ErasePersonalData(string tombstoneUserId)
    {
        AuthorName = ErasedPerson.Name;
        AuthorEmail = ErasedPerson.Email;
        AvatarUrl = null;
    }
}
