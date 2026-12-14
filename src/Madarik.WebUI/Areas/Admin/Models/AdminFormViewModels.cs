using System.ComponentModel.DataAnnotations;
using Madarik.Domain.Common;

namespace Madarik.WebUI.Areas.Admin.Models;

public sealed class AdminCreateInstructorViewModel
{
    [Required, MaxLength(InstructorProfileLimits.FullNameMax)]
    public string FullNameEn { get; set; } = string.Empty;

    [Required, MaxLength(InstructorProfileLimits.FullNameMax)]
    public string FullNameAr { get; set; } = string.Empty;

    [Required, MaxLength(InstructorProfileLimits.TitleMax)]
    public string TitleEn { get; set; } = string.Empty;

    [Required, MaxLength(InstructorProfileLimits.TitleMax)]
    public string TitleAr { get; set; } = string.Empty;

    [Required, MinLength(InstructorProfileLimits.BioSummaryMin), MaxLength(InstructorProfileLimits.BioSummaryMax)]   // InstructorProfileLimits: the instructor's own form too
    public string BioSummaryEn { get; set; } = string.Empty;

    [Required, MinLength(InstructorProfileLimits.BioSummaryMin), MaxLength(InstructorProfileLimits.BioSummaryMax)]
    public string BioSummaryAr { get; set; } = string.Empty;

    // Empty = no photo (the initial-letter avatar). A path on this site only, as ContentRules.SiteRelativeImageUrl in the
    // commands: the CSP allows same-origin images, and an outside link would track every visitor.
    [MaxLength(500)]
    [RegularExpression(@"^/[^/\\].*$", ErrorMessage = "Val_SiteImage")]
    public string? PhotoUrl { get; set; }
}

/// <summary>
/// The admin article form (create dialog and edit page). Same limits as Create/UpdateBlogPostCommandValidator, so a refused
/// article comes back with everything typed and the error under its field (a redirect used to drop up to 100,000 characters).
/// </summary>
public sealed class AdminBlogPostFormViewModel
{
    [Required, MaxLength(200)]
    public string TitleEn { get; set; } = string.Empty;

    [Required, MaxLength(200)]
    public string TitleAr { get; set; } = string.Empty;

    [Required, MaxLength(500)]
    public string ExcerptEn { get; set; } = string.Empty;

    [Required, MaxLength(500)]
    public string ExcerptAr { get; set; } = string.Empty;

    [Required, MaxLength(50000)]
    public string ContentHtmlEn { get; set; } = string.Empty;

    [Required, MaxLength(50000)]
    public string ContentHtmlAr { get; set; } = string.Empty;

    // Empty = the default journal cover. A path on this site only, as ContentRules.SiteRelativeImageUrl.
    [MaxLength(500)]
    [RegularExpression(@"^/[^/\\].*$", ErrorMessage = "Val_SiteImage")]
    public string? CoverImageUrl { get; set; }

    [Required]
    public Guid? CategoryId { get; set; }

    // Empty = the site's name as author.
    [MaxLength(100)]
    public string? AuthorName { get; set; }

    // The name on Arabic pages; empty = AuthorName.
    [MaxLength(100)]
    public string? AuthorNameAr { get; set; }
}
