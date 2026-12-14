using Madarik.Domain.Common;

namespace Madarik.Domain.Entities
{
    public sealed class BlogPost : AuditableEntity, ICreationTimed
    {
        public string TitleEn { get; private set; } = string.Empty;
        public string TitleAr { get; private set; } = string.Empty;
        public string Slug { get; private set; } = string.Empty;
        public string ExcerptEn { get; private set; } = string.Empty;
        public string ExcerptAr { get; private set; } = string.Empty;
        /// <summary>The two titles and the two excerpts after ArabicSearchNormalizer; blog search matches against it.</summary>
        public string SearchText { get; private set; } = string.Empty;
        public string ContentHtmlEn { get; private set; } = string.Empty;
        public string ContentHtmlAr { get; private set; } = string.Empty;
        public string CoverImageUrl { get; private set; } = string.Empty;
        public string AuthorName { get; private set; } = string.Empty;
        /// <summary>The author's name in Arabic for the Arabic pages; empty = AuthorName (the journal showed a Latin name on an Arabic page).</summary>
        public string AuthorNameAr { get; private set; } = string.Empty;
        /// <summary>null = the initial-letter avatar.</summary>
        public string? AuthorAvatarUrl { get; private set; }
        public string AuthorBioEn { get; private set; } = string.Empty;
        public string AuthorBioAr { get; private set; } = string.Empty;
        public DateTime PublishedAtUtc { get; private set; }

        public void StampCreated(DateTime nowUtc)
        {
            if (PublishedAtUtc == default)
                PublishedAtUtc = nowUtc;
        }

        public Guid CategoryId { get; private set; }
        public Category? Category { get; private set; }

        private readonly List<BlogComment> _comments = new();
        public IReadOnlyCollection<BlogComment> Comments => _comments.AsReadOnly();

        private BlogPost() { }

        public BlogPost(
            string titleEn, string titleAr, string slug,
            string excerptEn, string excerptAr,
            string contentHtmlEn, string contentHtmlAr,
            string coverImageUrl, Guid categoryId,
            string authorName, string authorNameAr = "")
        {
            TitleEn = titleEn.Trim();
            TitleAr = titleAr.Trim();
            Slug = slug.Trim().ToLowerInvariant();
            ExcerptEn = excerptEn.Trim();
            ExcerptAr = excerptAr.Trim();
            ContentHtmlEn = contentHtmlEn;
            ContentHtmlAr = contentHtmlAr;
            CoverImageUrl = coverImageUrl.Trim();
            CategoryId = categoryId;
            AuthorName = authorName.Trim();
            AuthorNameAr = authorNameAr.Trim();
            SearchText = ArabicSearchNormalizer.Combine(TitleEn, TitleAr, ExcerptEn, ExcerptAr);
        }

        public void UpdateContent(
            string titleEn, string titleAr,
            string excerptEn, string excerptAr,
            string contentHtmlEn, string contentHtmlAr,
            string coverImageUrl, Guid categoryId, string authorName, string authorNameAr)
        {
            TitleEn = titleEn.Trim();
            TitleAr = titleAr.Trim();
            ExcerptEn = excerptEn.Trim();
            ExcerptAr = excerptAr.Trim();
            ContentHtmlEn = contentHtmlEn;
            ContentHtmlAr = contentHtmlAr;
            CoverImageUrl = string.IsNullOrWhiteSpace(coverImageUrl) ? CoverImageUrl : coverImageUrl.Trim();
            CategoryId = categoryId;
            AuthorName = string.IsNullOrWhiteSpace(authorName) ? AuthorName : authorName.Trim();
            AuthorNameAr = authorNameAr.Trim();
            SearchText = ArabicSearchNormalizer.Combine(TitleEn, TitleAr, ExcerptEn, ExcerptAr);
        }
    }
}
