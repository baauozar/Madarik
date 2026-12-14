using System.ComponentModel.DataAnnotations;

namespace Madarik.WebUI.Models.Blog;

/// <summary>
/// The comment form under an article. Limits equal <c>CreateBlogCommentCommandValidator</c>; a refused comment
/// re-renders the article with the error under its field and the typed text kept.
/// </summary>
public sealed class BlogCommentFormViewModel
{
    public const int NameMax = 100;
    public const int EmailMax = 150;
    public const int MessageMax = 2000;

    public Guid BlogPostId { get; set; }

    public string Slug { get; set; } = string.Empty;

    [Required, MaxLength(NameMax)]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Val_EmailRequired"), EmailAddress(ErrorMessage = "Val_Email"), MaxLength(EmailMax)]
    public string Email { get; set; } = string.Empty;

    [Required, MaxLength(MessageMax)]
    public string Message { get; set; } = string.Empty;

    public Guid? ParentCommentId { get; set; }

    public string? WebsiteHoneypot { get; set; }
}
