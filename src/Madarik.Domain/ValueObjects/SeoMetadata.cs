namespace Madarik.Domain.ValueObjects;

public sealed record SeoMetadata
{
    public required string SlugEn { get; init; }
    public required string SlugAr { get; init; }
    public required string MetaTitleEn { get; init; }
    public required string MetaTitleAr { get; init; }
    public required string MetaDescriptionEn { get; init; }
    public required string MetaDescriptionAr { get; init; }
    public string? CanonicalUrl { get; init; }
    public string? OgImageUrl { get; init; }

    private SeoMetadata() { }

    public static SeoMetadata Create(
        string slugEn,
        string slugAr,
        string metaTitleEn,
        string metaTitleAr,
        string metaDescriptionEn,
        string metaDescriptionAr,
        string? canonicalUrl = null,
        string? ogImageUrl = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slugEn);
        ArgumentException.ThrowIfNullOrWhiteSpace(slugAr);
        ArgumentException.ThrowIfNullOrWhiteSpace(metaTitleEn);
        ArgumentException.ThrowIfNullOrWhiteSpace(metaTitleAr);

        return new SeoMetadata
        {
            SlugEn = slugEn.Trim().ToLowerInvariant(),
            SlugAr = slugAr.Trim(),
            MetaTitleEn = metaTitleEn.Trim(),
            MetaTitleAr = metaTitleAr.Trim(),
            MetaDescriptionEn = metaDescriptionEn.Trim(),
            MetaDescriptionAr = metaDescriptionAr.Trim(),
            CanonicalUrl = canonicalUrl?.Trim(),
            OgImageUrl = ogImageUrl?.Trim()
        };
    }
}
