using Madarik.Domain.Common;

namespace Madarik.Domain.Entities;

public sealed class CourseAnnouncement : AuditableEntity
{
    public Guid CourseId { get; private set; }
    public Course? Course { get; private set; }

    public string Title { get; private set; } = string.Empty;
    public string Content { get; private set; } = string.Empty;
    public bool IsPinned { get; private set; }

    private CourseAnnouncement() { }

    public CourseAnnouncement(
        Guid courseId,
        string title,
        string content,
        bool isPinned = false)
    {
        CourseId = courseId;
        Title = title.Trim();
        Content = content.Trim();
        IsPinned = isPinned;
    }

    public void Update(string title, string content, bool isPinned)
    {
        Title = title.Trim();
        Content = content.Trim();
        IsPinned = isPinned;
    }
}
