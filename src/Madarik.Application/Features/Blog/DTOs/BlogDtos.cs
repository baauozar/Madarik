namespace Madarik.Application.Features.Blog.DTOs
{
    public sealed record BlogPostSummaryDto(
      Guid Id,
      string TitleEn,
      string TitleAr,
      string Slug,
      string ExcerptEn,
      string ExcerptAr,
      string CoverImageUrl,
      string AuthorName,
      DateTime PublishedAtUtc,
      int CommentsCount)
    {
        /// <summary>Empty = AuthorName (CultureFormatter.Pick falls back to it).</summary>
        public string AuthorNameAr { get; init; } = string.Empty;
    }

    public sealed record BlogCommentDto(
        Guid Id,
        Guid? ParentCommentId,
        string AuthorName,
        string? AvatarUrl,
        string Message,
        DateTime CreatedAtUtc,
        IReadOnlyList<BlogCommentDto> Replies)
    {
        /// <summary>Hidden after a report: <see cref="Message"/> is empty and the page shows "Hidden by a moderator".</summary>
        public bool IsHiddenByModerator { get; init; }
    }

    public sealed record BlogPostDetailsDto(
        Guid Id,
        string TitleEn,
        string TitleAr,
        string Slug,
        string ContentHtmlEn,
        string ContentHtmlAr,
        string CoverImageUrl,
        string AuthorName,
        string? AuthorAvatarUrl,
        string AuthorBioEn,
        string AuthorBioAr,
        DateTime PublishedAtUtc,
        IReadOnlyList<BlogCommentDto> Comments)
    {
        /// <summary>Empty = AuthorName (CultureFormatter.Pick falls back to it).</summary>
        public string AuthorNameAr { get; init; } = string.Empty;

        /// <summary>The short summary the journal list shows; the article page writes it on its cover sheet.</summary>
        public string ExcerptEn { get; init; } = string.Empty;
        public string ExcerptAr { get; init; } = string.Empty;
    }
}
