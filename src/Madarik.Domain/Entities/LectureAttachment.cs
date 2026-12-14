using Madarik.Domain.Common;

namespace Madarik.Domain.Entities;

public sealed class LectureAttachment : AuditableEntity
{
    public Guid CourseLectureId { get; private set; }
    public CourseLecture? CourseLecture { get; private set; }

    public string TitleEn { get; private set; } = string.Empty;
    public string TitleAr { get; private set; } = string.Empty;
    public string FileUrl { get; private set; } = string.Empty;
    public long FileSizeBytes { get; private set; }

    private LectureAttachment() { }

    public LectureAttachment(
        Guid courseLectureId,
        string titleEn,
        string titleAr,
        string fileUrl,
        long fileSizeBytes = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(titleEn);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileUrl);

        CourseLectureId = courseLectureId;
        TitleEn = titleEn.Trim();
        TitleAr = string.IsNullOrWhiteSpace(titleAr) ? titleEn.Trim() : titleAr.Trim();
        FileUrl = fileUrl.Trim();
        FileSizeBytes = Math.Max(0, fileSizeBytes);
    }
}
