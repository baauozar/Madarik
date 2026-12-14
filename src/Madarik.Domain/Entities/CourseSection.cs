using Madarik.Domain.Common;

namespace Madarik.Domain.Entities
{
    public sealed class CourseSection : AuditableEntity
    {
        public Guid CourseId { get; private set; }
        public Course? Course { get; private set; }
        public string TitleEn { get; private set; } = string.Empty;
        public string TitleAr { get; private set; } = string.Empty;
        public int DisplayOrder { get; private set; }

        private readonly List<CourseLecture> _lectures = new();
        public IReadOnlyCollection<CourseLecture> Lectures => _lectures.AsReadOnly();

        private CourseSection() { }

        public CourseSection(Guid courseId, string titleEn, string titleAr, int displayOrder)
        {
            CourseId = courseId;
            TitleEn = titleEn.Trim();
            TitleAr = titleAr.Trim();
            DisplayOrder = displayOrder;
        }

        public void UpdateDetails(string titleEn, string titleAr, int displayOrder)
        {
            if (string.IsNullOrWhiteSpace(titleEn) || string.IsNullOrWhiteSpace(titleAr))
                throw new ArgumentException("Section titles are required.");
            TitleEn = titleEn.Trim();
            TitleAr = titleAr.Trim();
            DisplayOrder = Math.Max(0, displayOrder);
        }

        public void SetDisplayOrder(int displayOrder) => DisplayOrder = Math.Max(0, displayOrder);
    }
}
