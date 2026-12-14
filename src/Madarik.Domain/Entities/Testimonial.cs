using Madarik.Domain.Common;

namespace Madarik.Domain.Entities
{
    public sealed class Testimonial : AuditableEntity
    {
        public string StudentNameEn { get; private set; } = string.Empty;
        public string StudentNameAr { get; private set; } = string.Empty;
        public string QuoteEn { get; private set; } = string.Empty;
        public string QuoteAr { get; private set; } = string.Empty;
        /// <summary>null = the initial-letter avatar.</summary>
        public string? AvatarUrl { get; private set; }
        public int DisplayOrder { get; private set; }

        private Testimonial() { }

        public Testimonial(string studentNameEn, string studentNameAr, string quoteEn, string quoteAr, string? avatarUrl, int displayOrder = 1)
        {
            StudentNameEn = studentNameEn.Trim();
            StudentNameAr = studentNameAr.Trim();
            QuoteEn = quoteEn.Trim();
            QuoteAr = quoteAr.Trim();
            AvatarUrl = string.IsNullOrWhiteSpace(avatarUrl) ? null : avatarUrl.Trim();
            DisplayOrder = displayOrder;
        }

        public void Update(string studentNameEn, string studentNameAr, string quoteEn, string quoteAr, string? avatarUrl, int displayOrder)
        {
            StudentNameEn = studentNameEn.Trim();
            StudentNameAr = studentNameAr.Trim();
            QuoteEn = quoteEn.Trim();
            QuoteAr = quoteAr.Trim();
            AvatarUrl = string.IsNullOrWhiteSpace(avatarUrl) ? AvatarUrl : avatarUrl.Trim();
            DisplayOrder = displayOrder;
        }
    }
}
