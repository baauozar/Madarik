namespace Madarik.Application.Common.Interfaces;

/// <summary>
/// The per-course share image: a 1200 × 630 PNG per language, rendered in the background once a course is
/// published (and again when what it shows changes), stored under /uploads/og.
/// </summary>
public interface ICourseShareImages
{
    /// <summary>The site-relative path of the stored image, or null while none exists (the page then keeps its current image).</summary>
    string? StoredPath(Guid courseId, bool arabic);
}
