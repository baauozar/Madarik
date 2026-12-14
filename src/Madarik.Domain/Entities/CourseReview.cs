using Madarik.Domain.Common;

namespace Madarik.Domain.Entities;

public sealed class CourseReview : AuditableEntity, IErasablePersonalData
{
    /// <summary>Limits of the review text: read by the validator and the page model together so they never differ.</summary>
    public const int CommentMinLength = 3;
    public const int CommentMaxLength = 2000;

    public Guid CourseId { get; private set; }
    public Course? Course { get; private set; }

    /// <summary>The owner of the review. We use it to prevent a duplicate review instead of comparing by name.</summary>
    public string? ReviewerUserId { get; private set; }

    public string ReviewerName { get; private set; } = string.Empty;
    /// <summary>null = the initial-letter avatar.</summary>
    public string? ReviewerAvatarUrl { get; private set; }
    public string Comment { get; private set; } = string.Empty;
    public int Rating { get; private set; } = 5;

    private CourseReview() { }

    public CourseReview(
        Guid courseId,
        string reviewerName,
        string? reviewerAvatarUrl,
        string comment,
        int rating = 5,
        string? reviewerUserId = null)
    {
        CourseId = courseId;
        ReviewerUserId = string.IsNullOrWhiteSpace(reviewerUserId) ? null : reviewerUserId.Trim();
        ReviewerName = (reviewerName ?? string.Empty).Trim();
        ReviewerAvatarUrl = string.IsNullOrWhiteSpace(reviewerAvatarUrl) ? null : reviewerAvatarUrl.Trim();
        Comment = (comment ?? string.Empty).Trim();
        Rating = Math.Clamp(rating, 1, 5);
    }

    /// <summary>The student writes the review again: same row (one review per student, guarded by a unique index).</summary>
    public void Rewrite(string reviewerName, string comment, int rating)
    {
        ReviewerName = (reviewerName ?? string.Empty).Trim();
        Comment = (comment ?? string.Empty).Trim();
        Rating = Math.Clamp(rating, 1, 5);
    }

    public void ErasePersonalData(string tombstoneUserId)
    {
        ReviewerUserId = tombstoneUserId;
        ReviewerName = ErasedPerson.Name;
        ReviewerAvatarUrl = null;
    }
}
