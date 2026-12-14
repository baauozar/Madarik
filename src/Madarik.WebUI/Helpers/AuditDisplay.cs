using System.Text.RegularExpressions;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Application.Features.Courses.Commands.DeleteMyReview;
using Madarik.Infrastructure.BackgroundJobs;
using Madarik.WebUI.Formatting;
using Microsoft.Extensions.Localization;

namespace Madarik.WebUI.Helpers;

/// <summary>
/// The activity and audit tables in the reader's language: "Login.Success" became «دخول ناجح», "ApplicationUser" became
/// «حساب», and a sign-in row showed the whole user-agent header instead of «مدير · Chrome · Windows». The stored record
/// keeps the raw values (CSV export, search); only what the page shows changes. Unknown codes fall back to themselves.
/// </summary>
public static partial class AuditDisplay
{
    private static readonly Dictionary<string, string> ActionKeys = new(StringComparer.Ordinal)
    {
        ["Login.Success"] = "Activity_LoginSuccess",
        ["Login.Failed"] = "Activity_LoginFailed",
        ["Login.UnknownEmail"] = "Activity_LoginUnknownEmail",
        ["Logout"] = "Activity_Logout",
        ["Logout.StampNotRotated"] = "Activity_Logout",
        ["Account.Registered"] = "Activity_AccountRegistered",
        ["Account.RegisterExistingEmail"] = "Activity_RegisterExistingEmail",
        ["Account.EmailConfirmed"] = "Activity_EmailConfirmed",
        ["ConfirmEmailManually"] = "Activity_EmailConfirmed",
        ["Account.PasswordReset"] = "Activity_PasswordReset",
        ["AccountLockoutTriggered"] = "Activity_LockoutTriggered",
        ["LockUserAccount"] = "Activity_AccountLocked",
        ["UnlockUserAccount"] = "Activity_AccountUnlocked",
        ["DeleteUser"] = "Activity_AccountDeleted",
        ["RemoveRole"] = "Activity_RoleRemoved",
        ["ResetTwoFactor"] = "Activity_TwoFactorReset",
        ["TwoFactor.SetupStarted"] = "Activity_TwoFactorSetupStarted",
        ["TwoFactor.Enabled"] = "Activity_TwoFactorEnabled",
        ["TwoFactor.Disabled"] = "Activity_TwoFactorDisabled",
        ["TwoFactor.RecoveryCodesRegenerated"] = "Activity_RecoveryCodesRenewed",
        ["TwoFactorLoginVerified"] = "Activity_TwoFactorSignIn",
        ["TwoFactorRecoveryCodeUsed"] = "Activity_RecoveryCodeSignIn",
        ["ReplayOutboxDeadLetters"] = "Activity_MailRetried",
        ["ExportSystemSnapshot"] = "Activity_SnapshotExported",
        // ApproveInstructorProfileChangeCommandHandler.Action and RejectInstructorProfileChangeCommandHandler.Action
        ["ProfileChange.Approved"] = "Activity_ProfileChangeApproved",
        ["ProfileChange.Rejected"] = "Activity_ProfileChangeRejected",
        // PersonNameBidiCleanup: LegacyMarkerAction (v1 rows stay in the log), MarkerAction and CertificateNameAction
        [PersonNameBidiCleanup.LegacyMarkerAction] = "Activity_NamesBidiCleaned",
        [PersonNameBidiCleanup.LegacyV2MarkerAction] = "Activity_NamesBidiCleaned",
        [PersonNameBidiCleanup.MarkerAction] = "Activity_NamesBidiCleaned",
        [PersonNameBidiCleanup.CertificateNameAction] = "Activity_CertificateNameBidiCleaned",
        // A student withdrew their own review, lesson question or reply
        [DeleteMyCourseReviewCommandHandler.Action] = "Activity_DeletedByAuthor",
        [DeleteMyLectureQuestionCommandHandler.Action] = "Activity_DeletedByAuthor",
        [DeleteMyLectureAnswerCommandHandler.Action] = "Activity_DeletedByAuthor",
    };

    // Entity type names as stored by the interceptor and the activity logger.
    private static readonly Dictionary<string, string> EntityKeys = new(StringComparer.Ordinal)
    {
        ["ApplicationUser"] = "AuditEntity_Account",
        ["User"] = "AuditEntity_Account",
        ["Course"] = "AuditEntity_Course",
        ["CourseSection"] = "AuditEntity_Section",
        ["CourseLecture"] = "AuditEntity_Lesson",
        ["CourseQuiz"] = "AuditEntity_Quiz",
        ["QuizQuestion"] = "AuditEntity_QuizQuestion",
        ["LectureAttachment"] = "AuditEntity_Attachment",
        ["CourseAnnouncement"] = "AuditEntity_Announcement",
        ["Enrollment"] = "AuditEntity_Enrollment",
        ["Order"] = "AuditEntity_Order",
        ["CouponCode"] = "AuditEntity_Coupon",
        ["Category"] = "AuditEntity_Category",
        ["BlogPost"] = "AuditEntity_Article",
        ["BlogComment"] = "AuditEntity_Comment",
        ["CourseReview"] = "AuditEntity_Review",
        ["LectureQuestion"] = "AuditEntity_LessonQuestion",
        ["LectureAnswer"] = "AuditEntity_LessonReply",
        ["Testimonial"] = "AuditEntity_Testimonial",
        ["InstructorProfile"] = "AuditEntity_InstructorProfile",
        ["InstructorApplication"] = "AuditEntity_TeachingApplication",
        ["InstructorProfileChangeRequest"] = "AuditEntity_ProfileChange",
        ["ContactMessage"] = "AuditEntity_ContactMessage",
        ["ProjectSubmission"] = "AuditEntity_FinalProject",
        ["OutboxMessage"] = "AuditEntity_Mail",
        ["System"] = "AuditEntity_System",
        ["PersonNameBidiCleanup"] = "AuditEntity_System",
    };

    public static string Action(string action, IStringLocalizer l) =>
        ActionKeys.TryGetValue(action, out var key) ? l[key].Value
        : action.EndsWith(".Created", StringComparison.Ordinal) ? l["Activity_Created"].Value
        : action.EndsWith(".Updated", StringComparison.Ordinal) ? l["Activity_Updated"].Value
        : action.EndsWith(".Deleted", StringComparison.Ordinal) ? l["Activity_Deleted"].Value
        : action;

    // Named actions with a fixed tone. A new action name is neutral until it is listed here or matches a suffix rule,
    // so a look-alike ("Account.RegisteredByAdmin") never borrows a tone by substring.
    private static readonly HashSet<string> BadActions = new(StringComparer.Ordinal)
    {
        "Login.Failed", "Login.UnknownEmail", "AccountLockoutTriggered",
        "DeleteUser", "LockUserAccount", "RemoveRole", "ResetTwoFactor", "TwoFactor.Disabled",
    };

    private static readonly HashSet<string> OkActions = new(StringComparer.Ordinal)
    {
        "Account.Registered", "Login.Success", "TwoFactor.Enabled", "ProfileChange.Approved",
    };

    /// <summary>One explicit state per kind of event: destructive and failed = bad, creations and sign-ins = ok, edits = wait.</summary>
    public static string Tone(string action) => action switch
    {
        var a when BadActions.Contains(a) || a.EndsWith(".Deleted", StringComparison.Ordinal) => "badge badge--bad",
        var a when OkActions.Contains(a) || a.EndsWith(".Created", StringComparison.Ordinal) => "badge badge--ok",
        var a when a.EndsWith(".Updated", StringComparison.Ordinal) || a.StartsWith("CourseStatus", StringComparison.Ordinal) => "badge badge--wait",
        _ => "badge badge--muted"
    };

    public static string Entity(string entity, IStringLocalizer l) =>
        EntityKeys.TryGetValue(entity, out var key) ? l[key].Value : entity;

    /// <summary>
    /// A sign-in row as «Chrome · Windows» (stored as "Signed in (Admin) · Mozilla/5.0 …"); null for any other row,
    /// whose details stay as recorded. The role is left out: the person column already names who signed in.
    /// </summary>
    public static string? SignIn(string details)
    {
        var match = SignedIn().Match(details);
        return match.Success ? UserAgentSummary.Describe(match.Groups["ua"].Value) : null;
    }

    // Fixed sentences written by the activity logger (English), and the resource key that says the same in the page language.
    private static readonly Dictionary<string, string> FixedDetailKeys = new(StringComparer.Ordinal)
    {
        ["Email address confirmed"] = "AuditDetail_EmailConfirmed",
        ["Password reset via email link"] = "AuditDetail_PasswordReset",
        ["New authenticator key created after a password check"] = "AuditDetail_TotpSetupStarted",
        ["Authenticator app (TOTP) enabled; other sessions ended"] = "AuditDetail_TotpEnabled",
        ["New recovery codes generated (old ones revoked)"] = "AuditDetail_RecoveryCodesNew",
        ["Authenticator app (TOTP) disabled and key removed"] = "AuditDetail_TotpDisabled",
        ["Authenticator app (TOTP) disabled; removing the key was refused"] = "AuditDetail_TotpDisabledKeyKept",
        ["Account locked out due to repeated failed login attempts (Brute-Force Defense)."] = "AuditDetail_LockoutBruteForce",
        ["Authenticated via TOTP 2FA verification."] = "AuditDetail_TotpSignIn",
        ["Emergency 2FA backup recovery code used to sign in."] = "AuditDetail_RecoveryCodeSignIn",
        ["Sign-in attempt with an unregistered email"] = "AuditDetail_UnknownEmailAttempt",
        ["Signed out"] = "AuditDetail_SignedOut",
        ["Signed out, but the security stamp was not rotated"] = "AuditDetail_SignedOutStamp",
    };

    // Sentences with values in them: the pattern, the key, and the groups passed to the key in order.
    private static readonly (string Pattern, string Key)[] TemplateDetailKeys =
    [
        (@"^Re-queued (\d+) failed/dead-letter outbox messages$", "AuditDetail_MailRequeued"),
        (@"^Admin confirmed email for (.+)$", "AuditDetail_AdminConfirmedEmail"),
        (@"^Deleted account (.+)$", "AuditDetail_AccountDeleted"),
        (@"^Removed role '(.+)' from (.+)$", "AuditDetail_RoleRemoved"),
        (@"^Exported full JSON system snapshot \(SHA256: (.+)\)$", "AuditDetail_SnapshotExported"),
        (@"^Wrong password \(failed attempts: (\d+)\)$", "AuditDetail_WrongPassword"),
        (@"^Wrong password on an unconfirmed account \(failed attempts: (\d+)\)$", "AuditDetail_WrongPasswordUnconfirmed"),
    ];

    // What the entity logger writes first: "TitleEn=Intro" or "PaymentReference=DEMO-1", then " | Field: a → b; ..." for edits.
    private static readonly Dictionary<string, string> DescribedFieldKeys = new(StringComparer.Ordinal)
    {
        ["TitleEn"] = "AuditDetail_FieldTitle",
        ["NameEn"] = "AuditDetail_FieldName",
        ["FullNameEn"] = "AuditDetail_FieldName",
        ["Code"] = "AuditDetail_FieldCode",
        ["Email"] = "AuditDetail_FieldEmail",
        ["Subject"] = "AuditDetail_FieldSubject",
        ["PaymentReference"] = "AuditDetail_FieldPaymentReference",
        ["StudentDisplayNameEn"] = "AuditDetail_FieldStudent",
        ["ReviewerName"] = "AuditDetail_FieldReviewer",
        ["Id"] = "AuditDetail_FieldId",
    };

    /// <summary>
    /// The details column in the page language for the formats the site writes itself (English pages keep the recorded
    /// sentences and only reword "Field=value" lines); null when the text is not one of them (it then shows as recorded). Edits show how many fields changed, the full list stays
    /// in the stored record (the cell title and the CSV export).
    /// </summary>
    public static string? Details(string details, IStringLocalizer l)
    {
        if (string.IsNullOrWhiteSpace(details)) return null;
        // Sentences and templates are recorded in English already; the "Field=value" lines read raw in both languages.
        var rtl = CultureFormatter.IsRtl;

        if (rtl && FixedDetailKeys.TryGetValue(details, out var fixedKey)) return l[fixedKey].Value;

        try
        {
            // A background job's row count ("4 rows changed"), counted in both languages: «4 سجلات», never "1 rows".
            var rows = RowsChanged().Match(details);
            if (rows.Success && int.TryParse(rows.Groups["n"].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var count))
                return CountedText.Of(l, "Count_RowsChanged").For(count);

            foreach (var (pattern, key) in rtl ? TemplateDetailKeys : [])
            {
                var m = Regex.Match(details, pattern, RegexOptions.None, TimeSpan.FromMilliseconds(100));
                if (m.Success) return string.Format(System.Globalization.CultureInfo.CurrentCulture, l[key].Value, m.Groups.Cast<Group>().Skip(1).Select(g => (object)g.Value).ToArray());
            }

            var admin = AdminAccountSentence().Match(details);
            if (rtl && admin.Success)
            {
                var email = admin.Groups["e"].Value;
                var text = admin.Groups["what"].Value switch
                {
                    "reset 2FA for" => l["AuditDetail_AdminReset2FA"].Value,
                    "Locked account" => l["AuditDetail_AccountLocked"].Value,
                    _ => l["AuditDetail_AccountUnlocked"].Value,
                };
                text = string.Format(System.Globalization.CultureInfo.CurrentCulture, text, email);
                return admin.Groups["partly"].Success ? $"{text}، {l["AuditDetail_PartlySaved"].Value}" : text;
            }

            var described = DescribedEntity().Match(details);
            if (described.Success && DescribedFieldKeys.TryGetValue(described.Groups["f"].Value, out var fieldKey))
            {
                var field = l[fieldKey].Value;
                var value = described.Groups["v"].Value;
                var changes = described.Groups["c"].Success
                    ? described.Groups["c"].Value.Split("; ", StringSplitOptions.RemoveEmptyEntries).Length
                    : 0;
                return changes == 0
                    ? string.Format(System.Globalization.CultureInfo.CurrentCulture, l["AuditDetail_Described"].Value, field, value)
                    : string.Format(System.Globalization.CultureInfo.CurrentCulture, l["AuditDetail_DescribedChanged"].Value, field, value, CountedText.Of(l, "Count_Changes").For(changes));
            }
        }
        catch (RegexMatchTimeoutException)
        {
            // Show the recorded text.
        }

        return null;
    }

    /// <summary>True when the record is the actor's own account (every sign-in): the target column then says nothing new.</summary>
    public static bool IsOwnAccount(string entity, string entityId, string actorUserId) =>
        EntityKeys.TryGetValue(entity, out var key) && key == "AuditEntity_Account"
        && string.Equals(entityId, actorUserId, StringComparison.Ordinal);

    [GeneratedRegex(@"^(?:Admin (?<what>reset 2FA for)|(?<what>Locked account|Unlocked account)) (?<e>\S+)(?<partly> \(partly saved: .*\))?$", RegexOptions.Singleline, 100)]
    private static partial Regex AdminAccountSentence();

    [GeneratedRegex(@"^(?<f>[A-Za-z]+)=(?<v>.*?)(?: \| (?<c>.*))?$", RegexOptions.Singleline, 100)]
    private static partial Regex DescribedEntity();

    [GeneratedRegex(@"^(?<n>[0-9]{1,9}) rows changed$", RegexOptions.None, 100)]
    private static partial Regex RowsChanged();

    [GeneratedRegex(@"^Signed in \([^)]*\)(?: · (?<ua>.*))?$", RegexOptions.Singleline)]
    private static partial Regex SignedIn();
}
