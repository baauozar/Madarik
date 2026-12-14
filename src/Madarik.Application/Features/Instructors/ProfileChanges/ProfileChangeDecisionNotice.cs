using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Features.Notices;
using Madarik.Domain.Events;

namespace Madarik.Application.Features.Instructors.ProfileChanges;

/// <summary>
/// Tells the instructor about the admin's decision: an inbox notice and an outbox email in their saved language (ordinary
/// priority), staged before the decision's save so they commit with it. Nothing is sent when the admin owns the profile.
/// </summary>
public static class ProfileChangeDecisionNotice
{
    public const string Kind = "ProfileChangeDecision";
    public const string Link = "/instructor/profile";

    public const string ApprovedEn = "Your instructor profile changes were approved and are now public.";
    public const string ApprovedAr = "اعتُمدت تعديلات ملفك كمدرّس وصارت ظاهرة للجميع.";

    // No reason in the notice: it is in the email and on the profile page; a notice shows in a menu others may glance at.
    public const string RejectedEn = "Your instructor profile changes were not approved.";
    public const string RejectedAr = "لم تُعتمد تعديلات ملفك كمدرّس.";

    /// <returns>True when the instructor was notified (the caller then pushes the live notice after saving).</returns>
    public static async Task<bool> StageAsync(
        IAppDbContext dbContext,
        IUserDirectory userDirectory,
        AppOptions appOptions,
        string? instructorUserId,
        string? adminUserId,
        bool approved,
        string? reason,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(instructorUserId) || string.Equals(instructorUserId, adminUserId, StringComparison.Ordinal))
            return false;

        var email = await userDirectory.GetEmailAsync(instructorUserId, ct);
        if (!string.IsNullOrWhiteSpace(email))
        {
            var ar = await userDirectory.PrefersArabicAsync(email, ct) ?? false;
            var body = (approved, ar) switch
            {
                (true, true) => ApprovedAr,
                (true, false) => ApprovedEn,
                (false, true) => $"{RejectedAr} السبب: {reason}",
                (false, false) => $"{RejectedEn} Reason: {reason}"
            };
            await dbContext.OutboxMessages.AddAsync(EmailTemplates.BuildGenericNotificationEmail(
                email,
                subject: ar ? "قرار تعديل ملفك كمدرّس" : "Your instructor profile changes",
                eyebrow: ar ? "مراجعة الملف" : "Profile review",
                heading: approved
                    ? (ar ? "اعتُمدت تعديلاتك" : "Your changes were approved")
                    : (ar ? "لم تُعتمد تعديلاتك" : "Your changes were not approved"),
                bodyText: body,
                ctaLabel: ar ? "فتح ملفي" : "Open my profile",
                ctaUrl: appOptions.BuildAbsoluteUrl(Link, ar),
                isArabic: ar), ct);
        }

        NoticeInbox.Add(dbContext, instructorUserId, Kind,
            approved ? ApprovedEn : RejectedEn,
            approved ? ApprovedAr : RejectedAr,
            Link);
        return true;
    }

    /// <summary>The live notice, after the decision was saved; nothing when <see cref="StageAsync"/> notified no one.</summary>
    public static Task PushAsync(IRealtimeNotificationService notifications, string? instructorUserId, bool notified, bool approved)
        => notified && !string.IsNullOrWhiteSpace(instructorUserId)
            ? notifications.NotifyUserAsync(instructorUserId, Kind,
                approved ? ApprovedEn : RejectedEn, approved ? ApprovedAr : RejectedAr, CancellationToken.None)
            : Task.CompletedTask;
}
