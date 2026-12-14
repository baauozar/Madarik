using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Domain.Entities;
using Madarik.Domain.Events;

namespace Madarik.Application.Features.Instructors.Commands;

/// <summary>
/// The email about the decision on a teaching application, sent to the applicant in their saved language. The decision used to be saved with no notification, so the applicant did not know they were accepted or rejected.
/// It is added to the Outbox before SaveChanges so it is saved together with the decision itself.
/// </summary>
public static class InstructorApplicationDecisionEmail
{
    public static async Task<OutboxMessage?> BuildAsync(
        IUserDirectory userDirectory,
        AppOptions appOptions,
        InstructorApplication application,
        bool approved,
        CancellationToken ct)
    {
        var email = await userDirectory.GetEmailAsync(application.ApplicantUserId, ct);
        if (string.IsNullOrWhiteSpace(email))
            return null;

        var ar = await userDirectory.PrefersArabicAsync(email, ct) ?? false;
        var body = (approved, ar) switch
        {
            (true, true) => "اعتُمد طلبك للتدريس في مَدارِك. سجّل الدخول من جديد لتفتح لوحة المدرّس وتبدأ أول دورة لك.",
            (true, false) => "Your application to teach on Madarik was approved. Sign in again to open the instructor dashboard and start your first course.",
            (false, true) => $"لم يُعتمد طلبك للتدريس هذه المرة. السبب: {application.RejectionReason}",
            (false, false) => $"Your application to teach was not approved this time. Reason: {application.RejectionReason}"
        };

        return EmailTemplates.BuildGenericNotificationEmail(
            email,
            subject: ar ? "قرار طلب التدريس" : "Your instructor application",
            eyebrow: ar ? "طلب التدريس" : "Instructor application",
            heading: approved
                ? (ar ? "اعتُمد طلبك" : "Your application was approved")
                : (ar ? "لم يُعتمد طلبك" : "Your application was not approved"),
            bodyText: body,
            ctaLabel: approved ? (ar ? "تسجيل الدخول" : "Sign in") : (ar ? "فتح لوحتي" : "Open my dashboard"),
            ctaUrl: appOptions.BuildAbsoluteUrl(approved ? "/account/login" : "/student/dashboard", ar),
            isArabic: ar);
    }
}
