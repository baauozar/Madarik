using Madarik.Domain.Common;
using Madarik.Domain.Enums;

namespace Madarik.Domain.Entities;

/// <summary>
/// One person's report of a blog comment or a lounge message. One row per reporter and item; many reporters on
/// one item show as one moderation row with a count. The item is referenced by id only: lounge messages are trimmed after
/// 90 days and the report outlives them. <see cref="CourseId"/> scopes lounge reports to the course's own instructor.
/// </summary>
public sealed class ContentReport : AuditableEntity, ICreationTimed, IErasablePersonalData
{
    public const int MaxNoteLength = 300;

    public ReportTarget Target { get; private set; }
    public Guid TargetId { get; private set; }
    /// <summary>The lounge's course; null for a blog comment.</summary>
    public Guid? CourseId { get; private set; }
    public string ReporterUserId { get; private set; } = string.Empty;
    public ReportReason Reason { get; private set; }
    public string? Note { get; private set; }
    public ReportStatus Status { get; private set; } = ReportStatus.Open;
    public DateTime ReportedAtUtc { get; private set; }
    public DateTime? ResolvedAtUtc { get; private set; }

    private ContentReport() { }

    public ContentReport(ReportTarget target, Guid targetId, Guid? courseId, string reporterUserId, ReportReason reason, string? note)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reporterUserId);
        if (!Enum.IsDefined(target)) throw new ArgumentOutOfRangeException(nameof(target));
        if (!Enum.IsDefined(reason)) throw new ArgumentOutOfRangeException(nameof(reason));
        Target = target;
        TargetId = targetId;
        CourseId = courseId;
        ReporterUserId = reporterUserId;
        Reason = reason;
        var trimmed = note?.Trim();
        Note = string.IsNullOrEmpty(trimmed) ? null : trimmed.Length <= MaxNoteLength ? trimmed : trimmed[..MaxNoteLength];
    }

    public bool IsOpen => Status == ReportStatus.Open;

    /// <summary>The reasons each target offers.</summary>
    public static bool ReasonFits(ReportTarget target, ReportReason reason) => target == ReportTarget.Lesson
        ? reason is ReportReason.DoesNotPlay or ReportReason.WrongVideo or ReportReason.Other
        : reason is ReportReason.Spam or ReportReason.Abusive or ReportReason.OffTopic or ReportReason.Other;

    /// <summary>
    /// A lesson reported again after its report was resolved (the video broke again): the same row opens again with the new
    /// reason and note, so there is still one row per student and lesson and at most one open.
    /// </summary>
    public void Reopen(ReportReason reason, string? note, DateTime nowUtc)
    {
        if (Target != ReportTarget.Lesson || IsOpen)
            return;
        if (!ReasonFits(Target, reason)) throw new ArgumentOutOfRangeException(nameof(reason));
        Status = ReportStatus.Open;
        Reason = reason;
        var trimmed = note?.Trim();
        Note = string.IsNullOrEmpty(trimmed) ? null : trimmed.Length <= MaxNoteLength ? trimmed : trimmed[..MaxNoteLength];
        ReportedAtUtc = nowUtc;
        ResolvedAtUtc = null;
    }

    public void Resolve(ReportStatus outcome, DateTime nowUtc)
    {
        if (outcome == ReportStatus.Open || !IsOpen)
            return;
        Status = outcome;
        ResolvedAtUtc = nowUtc;
    }

    public void StampCreated(DateTime nowUtc)
    {
        if (ReportedAtUtc == default)
            ReportedAtUtc = nowUtc;
    }

    /// <summary>The report stays (moderators still see the count) without the reporter's words.</summary>
    public void ErasePersonalData(string tombstoneUserId)
    {
        ReporterUserId = tombstoneUserId;
        Note = null;
    }
}
