using Madarik.Application.Common.Caching;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// Every command in Application decides explicitly: either it changes what visitors see and carries <see cref="IInvalidatesPublicCache"/>,
/// or it is in the list below (private data that does not appear on a cached public page). A new command with no decision fails the test.
/// </summary>
public sealed class PublicCacheCommandCoverageTests
{
    private static readonly HashSet<string> PrivateCommands =
    [
        // Account and identity (nothing public)
        "AssignUserRoleCommand",
        "ConfirmEmailChangeCommand",
        "ConfirmEmailCommand",
        "ConfirmUserEmailCommand",
        "NotifyPasswordChangedCommand",
        "RegisterAccountCommand",
        "RemoveUserRoleCommand",
        "RequestEmailChangeCommand",
        "RequestPasswordResetCommand",
        "ResendEmailConfirmationCommand",
        "ResetPasswordCommand",
        "ResetUserTwoFactorCommand",
        "SetMyPreferredLanguageCommand",
        "SetUserLockoutCommand",
        "UpdateMyNameCommand", // the name in published reviews is a snapshot from when they were written; it does not change here
        // Classroom (enrolled students only)
        "AskLectureQuestionCommand",
        "CompleteLectureCommand",
        "CreateCourseAnnouncementCommand",
        "CreateStudentLectureNoteCommand",
        "DeleteCourseAnnouncementCommand",
        "DeleteMyLectureAnswerCommand",   // lesson questions and replies show in the classroom only
        "DeleteMyLectureQuestionCommand",
        "DeleteMyNoteCommand",
        "DeleteStudentLectureNoteCommand",
        "ModerateLectureQuestionCommand",
        "ReplyLectureQuestionCommand",
        "ReportLectureQuestionCommand",
        "ReviewProjectSubmissionCommand",
        "SaveVideoHeartbeatCommand",
        "SendCourseChatMessageCommand",
        "SubmitProjectRepositoryCommand",
        "UpdateCourseAnnouncementCommand", // announcements are shown in the classroom only, never on a public page
        "SubmitQuizAttemptCommand",
        "UpdateMyNoteCommand",
        // Admin inbox, coupons and operations
        "CreateBlogCommentCommand", // starts unapproved, so it does not appear until the admin approves it (and that is a command that clears the cache)
        "CreateContactMessageCommand",
        "CreateStudentMessageCommand", // a student's message and its status show only on signed-in pages
        "CloseContactMessageCommand",
        "CreateCouponCommand",
        "DeleteContactMessageCommand",
        "DeleteCouponCommand",
        "MarkContactMessageReadCommand",
        "ReapplyToTeachCommand",
        "RejectInstructorApplicationCommand",
        "ReplayOutboxDeadLettersCommand",
        "SendOfficialEmailCommand", // an email and the admin's own records; a reply's status shows only on signed-in pages
        "ToggleCouponCommand",
        "UpdateCouponCommand", // coupons show only on the signed-in checkout page, which is never output-cached
        // Draft to review (the course is not public yet)
        "SubmitCourseForReviewCommand",
        // Instructor profile review: a save (or withdrawal) stages a proposal and a rejection keeps the live text;
        // only the approval changes the public profile, and it clears the cache
        "SaveMyInstructorProfileCommand",
        "RejectInstructorProfileChangeCommand",
        // Private to the account, filled in after load and never in a cached page
        "SaveCourseCommand",
        "RemoveSavedCourseCommand",
        "SetWeeklyGoalCommand",
        "OpenNoticeCommand",
        "MarkAllNoticesReadCommand",
        // A report changes nothing visitors see; dismissing keeps the item (hiding it is HideReportedContentCommand, which clears)
        "ReportContentCommand",
        "DismissReportsCommand",
        "ResolveLessonReportsCommand",
    ];

    [Fact]
    public void EveryCommand_EitherInvalidatesThePublicCache_OrIsListedAsPrivate()
    {
        var commands = typeof(IInvalidatesPublicCache).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && t.Name.EndsWith("Command", StringComparison.Ordinal)
                        && t.GetInterfaces().Any(i => i.Namespace == "Mediator"))
            .ToList();

        var undecided = commands
            .Where(t => !typeof(IInvalidatesPublicCache).IsAssignableFrom(t) && !PrivateCommands.Contains(t.Name))
            .Select(t => t.Name).Order().ToList();
        Assert.True(undecided.Count == 0, "Undecided: " + string.Join(", ", undecided));

        var staleEntries = PrivateCommands.Except(commands.Where(t => !typeof(IInvalidatesPublicCache).IsAssignableFrom(t)).Select(t => t.Name)).ToList();
        Assert.True(staleEntries.Count == 0, "Listed as private but missing or tagged: " + string.Join(", ", staleEntries));
    }
}
