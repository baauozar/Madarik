using Madarik.Domain.Common;
using Madarik.Domain.Exceptions;

namespace Madarik.Domain.Entities
{
    public sealed class CourseLecture : AuditableEntity
    {
        public Guid CourseSectionId { get; private set; }
        public CourseSection? CourseSection { get; private set; }
        public string TitleEn { get; private set; } = string.Empty;
        public string TitleAr { get; private set; } = string.Empty;
        public string DurationFormatted { get; private set; } = string.Empty;

        /// <summary>DurationFormatted ("m:ss" or "h:mm:ss") in seconds, or null if it is not valid.</summary>
        public int? DurationSeconds() => ParseDurationSeconds(DurationFormatted);

        /// <summary>"m:ss" or "h:mm:ss" in seconds, or null if it is not valid.</summary>
        public static int? ParseDurationSeconds(string? durationFormatted)
        {
            if (string.IsNullOrWhiteSpace(durationFormatted)) return null;
            var parts = durationFormatted.Split(':');
            if (parts.Length is < 2 or > 3) return null;
            var total = 0;
            foreach (var part in parts)
            {
                if (!int.TryParse(part, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) || n < 0)
                    return null;
                total = total * 60 + n;
            }
            return total > 0 ? total : null;
        }
        public string? VideoUrl { get; private set; }
        public bool IsFreePreview { get; private set; }
        public int DisplayOrder { get; private set; }
        public string? VideoEmbedUrl { get; private set; }

        // Edit the constructor or add a method to update it:
        public void UpdateDetails(string titleEn, string titleAr, string durationFormatted, bool isFreePreview)
        {
            TitleEn = titleEn.Trim();
            TitleAr = titleAr.Trim();
            DurationFormatted = durationFormatted.Trim();
            IsFreePreview = isFreePreview;
        }

        public void SetDisplayOrder(int displayOrder) => DisplayOrder = Math.Max(0, displayOrder);

        /// <summary>Empty = no video. Any other value is stored as the safe embed link (VideoEmbedAllowlist), or refused.</summary>
        public void UpdateVideoUrl(string? videoEmbedUrl)
        {
            if (string.IsNullOrWhiteSpace(videoEmbedUrl))
            {
                VideoEmbedUrl = null;
                return;
            }

            if (!VideoEmbedAllowlist.TryNormalize(videoEmbedUrl, out var embed))
                throw new BusinessRuleException(
                    "The lesson video must be a YouTube or Vimeo link.",
                    "يجب أن يكون فيديو الدرس رابطاً من YouTube أو Vimeo.");
            VideoEmbedUrl = embed;
        }
        private CourseLecture() { }

        public CourseLecture(Guid courseSectionId, string titleEn, string titleAr, string durationFormatted, int displayOrder, bool isFreePreview = false)
        {
            CourseSectionId = courseSectionId;
            TitleEn = titleEn.Trim();
            TitleAr = titleAr.Trim();
            DurationFormatted = durationFormatted.Trim();
            DisplayOrder = displayOrder;
            IsFreePreview = isFreePreview;
        }
    }
}
