using System.Text.RegularExpressions;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// An instructor's edit to a published course, its curriculum, quizzes or attachments sends it back to
/// PendingReview, and new curriculum commands must do the same. Only three paths were tested and nothing stopped a new
/// command from skipping the call. Every handler of a section, lesson, quiz or attachment command calls
/// RequireReReviewIfInstructorEditAsync, except the student-side actions listed here.
/// </summary>
public sealed partial class CurriculumEditsAlwaysGoBackToReviewTests
{
    // Student or learner actions on a lesson or quiz: they do not change the course content.
    private static readonly HashSet<string> StudentSide =
    [
        "CompleteLectureCommandHandler", "SubmitQuizAttemptCommandHandler",
        "CreateStudentLectureNoteCommandHandler", "DeleteStudentLectureNoteCommandHandler",
        "AskLectureQuestionCommandHandler", "ReplyLectureQuestionCommandHandler",
        "ReportLectureQuestionCommandHandler", "ModerateLectureQuestionCommandHandler",
        "DeleteMyLectureQuestionCommandHandler", "DeleteMyLectureAnswerCommandHandler",
    ];

    [GeneratedRegex(@"public sealed class (\w*(?:Section|Lecture|Quiz|Attachment|Curriculum)\w*CommandHandler)\b")]
    private static partial Regex CurriculumHandler();

    [Fact]
    public void EveryCurriculumHandler_SendsAnInstructorEditBackToReview()
    {
        var found = new List<string>();
        var missing = new List<string>();
        foreach (var file in Directory.EnumerateFiles(RepoPaths.Src("Madarik.Application", "Features"), "*.cs", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            foreach (Match handler in CurriculumHandler().Matches(text))
            {
                var name = handler.Groups[1].Value;
                found.Add(name);
                if (StudentSide.Contains(name))
                    continue;

                // The handler's own text: up to the next top-level type in the file.
                var next = text.IndexOf("\npublic sealed ", handler.Index + handler.Length, StringComparison.Ordinal);
                var body = text[handler.Index..(next < 0 ? text.Length : next)];
                if (!body.Contains("RequireReReview", StringComparison.Ordinal))
                    missing.Add($"{Path.GetFileName(file)}: {name}");
            }
        }

        Assert.Contains("AddQuizQuestionToSectionCommandHandler", found);   // the scan sees the handlers
        Assert.Contains("DeleteLectureAttachmentCommandHandler", found);
        Assert.Empty(missing);
    }
}
