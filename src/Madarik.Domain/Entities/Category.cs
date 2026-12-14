using Madarik.Domain.Common;

namespace Madarik.Domain.Entities
{
    public sealed class Category : AuditableEntity
    {
        public string NameEn { get; private set; } = string.Empty;
        public string NameAr { get; private set; } = string.Empty;
        public string Slug { get; private set; } = string.Empty;
        public Guid? ParentCategoryId { get; private set; }
        public Category? ParentCategory { get; private set; }

        private readonly List<Category> _subCategories = new();
        public IReadOnlyCollection<Category> SubCategories => _subCategories.AsReadOnly();

        private readonly List<Course> _courses = new();
        public IReadOnlyCollection<Course> Courses => _courses.AsReadOnly();

        private Category() { }

        public Category(string nameEn, string nameAr, string slug, Guid? parentCategoryId = null)
        {
            UpdateDetails(nameEn, nameAr, slug, parentCategoryId);
        }

        public void UpdateDetails(string nameEn, string nameAr, string slug, Guid? parentCategoryId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(nameEn);
            ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
            ArgumentException.ThrowIfNullOrWhiteSpace(slug);

            // The catalogue link (?category=) is cached only in this form (lowercase a-z, digits, Arabic letters, single hyphens).
            var normalizedSlug = NormalizeSlug(slug);
            if (normalizedSlug.Length == 0)
                throw new ArgumentException("The slug needs at least one letter or digit.", nameof(slug));

            NameEn = nameEn.Trim();
            NameAr = nameAr.Trim();
            Slug = normalizedSlug;
            ParentCategoryId = parentCategoryId;
        }

        /// <summary>The stored form of a category slug: spaces and underscores become hyphens, other symbols are dropped.</summary>
        public static string NormalizeSlug(string? slug) => BilingualSlugGenerator.GenerateSlug((slug ?? string.Empty).AsSpan());
    }
}
