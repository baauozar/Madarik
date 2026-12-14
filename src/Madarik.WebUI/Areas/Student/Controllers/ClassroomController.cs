using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Application.Features.Classroom.Queries;
using Madarik.Application.Features.Courses.Queries.GetCourseDetails;
using Madarik.Application.Features.Student;
using Madarik.Domain.Exceptions;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Formatting;
using Madarik.WebUI.Helpers;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Areas.Student.Controllers;

public sealed class ClassroomController(
    ISender sender,
    ICurrentUser currentUser,
    IRequestThrottle throttle) : StudentBaseController
{
    /// <summary>Four hours: the longest position or length a lesson video can report.</summary>
    private const int MaxVideoSeconds = VideoTimestamp.MaxSeconds;

    private static readonly TimeSpan LectureCompletionInterval = TimeSpan.FromSeconds(10);

    [HttpGet("/student/classroom/{courseSlug}/{lectureId:guid?}")]
    public async Task<IActionResult> Index(
        string courseSlug,
        Guid? lectureId,
        int qPage = 1,
        CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? string.Empty;
        ClassroomViewDto model;
        try
        {
            model = await sender.Send(new GetClassroomQuery(userId, courseSlug, lectureId), ct);
        }
        catch (NotFoundException)
        {
            // A classroom link for a course the student is not enrolled in (or was refunded): the public course page with a notice instead of a silent 404.
            // A course the public cannot see gives 404, as its course page would. The redirect goes straight to the
            // course address in the page language (one hop); a ?culture= from the URL is carried on by RedirectsKeepTheQueryCultureFilter.
            var course = await sender.Send(new GetCourseDetailsQuery(courseSlug), ct);
            if (course is null)
                return NotFound();

            Notify(Text("Ctl_StudentClassroom_NotEnrolled"), ToastKind.Info);
            return Redirect(LocalUrl.Encode(SeoLinks.CoursePath(course.Slug, course.SlugAr)));
        }

        if (model is null)
            return RedirectToAction("Index", "Dashboard");

        if (model.RequestedLectureLocked)
            Notify(Text("Ctl_StudentClassroom_LectureLocked"), ToastKind.Info);

        if (model.ActiveLecture is not null)
        {
            var engagement = await sender.Send(new GetLectureEngagementBundleQuery(
                model.EnrollmentId,
                model.ActiveLecture.Id,
                userId,
                Math.Max(1, qPage)), ct);

            ViewData["Engagement"] = engagement;
        }

        // Fetch the latest pinned and recent course announcements in one light query (no N+1)
        var announcements = await sender.Send(new GetClassroomAnnouncementsQuery(model.CourseId), ct);

        ViewData["CourseAnnouncements"] = announcements;

        return View(model);
    }

    [HttpPost("/student/classroom/complete-lecture")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CompleteLecture(
         Guid enrollmentId,
         Guid courseLectureId,
         string courseSlug,
         Guid? nextLectureId,
         int lastWatchedSecond = 60,
         int playerDurationSeconds = 0,
         int pendingPlayedSeconds = 0,
         CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? string.Empty;

        // The seconds watched since the last heartbeat come with the form (the same real-time cap as a heartbeat), so the
        // check below sees the whole viewing.
        if (pendingPlayedSeconds > 0)
        {
            await sender.Send(new SaveVideoHeartbeatCommand(
                enrollmentId,
                courseLectureId,
                userId,
                Math.Clamp(lastWatchedSecond, 0, MaxVideoSeconds),
                Math.Clamp(pendingPlayedSeconds, 0, MaxVideoSeconds)), ct);
        }

        // Stop scripts from finishing lessons automatically: one lesson every 10 seconds per student
        var gate = await throttle.TryAcquireAsync($"lecture-complete:{userId}", LectureCompletionInterval, ct);
        if (!gate.Acquired)
        {
            var waitSecs = gate.RetryAfterSeconds;
            Notify(Text("Ctl_StudentClassroom_PleaseWaitSBeforeMarkingThe", waitSecs), ToastKind.Info);
            return RedirectToAction(nameof(Index), new { courseSlug, lectureId = courseLectureId });
        }

        var result = await sender.Send(new CompleteLectureCommand(
            userId,
            currentUser.Email ?? string.Empty,
            enrollmentId,
            courseLectureId,
            Math.Clamp(lastWatchedSecond, 0, MaxVideoSeconds),
            Math.Clamp(playerDurationSeconds, 0, MaxVideoSeconds)), ct);

        if (result.AwaitingQuizzes)
            Notify(Text("Ctl_StudentClassroom_AllLecturesDonePassTheSection"));
        else if (result.CourseCompleted && result.ProgressPercentage == 100 && nextLectureId is null)
            Notify(Text("Ctl_StudentClassroom_CongratulationsCourseCompletedYourCertificateIs"));

        return RedirectToAction(nameof(Index), new { courseSlug, lectureId = nextLectureId ?? courseLectureId });
    }

    [HttpPost("/student/classroom/heartbeat")]
    [EnableRateLimiting("segmented")] // a DB read and write per call
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Heartbeat(
        Guid enrollmentId,
        Guid courseLectureId,
        int positionSeconds,
        int playedSeconds,
        CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;
        // Ownership and the real-time cap on played seconds are inside SaveVideoHeartbeatCommandHandler / LectureWatchProgress
        var recorded = await sender.Send(new SaveVideoHeartbeatCommand(
            enrollmentId,
            courseLectureId,
            userId,
            Math.Clamp(positionSeconds, 0, MaxVideoSeconds),
            Math.Clamp(playedSeconds, 0, MaxVideoSeconds)), ct);

        // The total on record goes back to the page: its watch bar and the "complete" button follow the server's own count,
        // not a sum kept in the browser (the server may credit a little less, e.g. at 2x speed).
        return Json(new { played = recorded });
    }

    [HttpPost("/student/classroom/add-note")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddNote(
        Guid courseLectureId,
        string courseSlug,
        string? videoTimestampSeconds,
        string noteContent,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(noteContent))
        {
            await sender.Send(new CreateStudentLectureNoteCommand(
                courseLectureId,
                currentUser.UserId ?? string.Empty,
                // Seconds from the script, or the "mm:ss" text when the form was sent before it ran (clamped).
                VideoTimestamp.ToSeconds(videoTimestampSeconds),
                noteContent.Trim()), ct);
            Notify(Text("Ctl_StudentClassroom_NoteSavedToYourNotebook"));
        }

        return RedirectToAction(nameof(Index), new { courseSlug, lectureId = courseLectureId });
    }

    [HttpPost("/student/classroom/delete-note")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteNote(
        Guid noteId,
        Guid courseLectureId,
        string courseSlug,
        CancellationToken ct)
    {
        await sender.Send(new DeleteStudentLectureNoteCommand(
            noteId,
            currentUser.UserId ?? string.Empty), ct);

        return RedirectToAction(nameof(Index), new { courseSlug, lectureId = courseLectureId });
    }

    [HttpPost("/student/classroom/ask-question")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AskQuestion(
        Guid courseLectureId,
        string courseSlug,
        string? videoTimestampSeconds,
        string questionText,
        CancellationToken ct)
    {
        var authorName = await currentUser.GetDisplayNameAsync(IsRtl, ct);

        await sender.Send(new AskLectureQuestionCommand(
            courseLectureId,
            currentUser.UserId ?? string.Empty,
            authorName,
            VideoTimestamp.ToSeconds(videoTimestampSeconds),
            questionText), ct);

        Notify(Text("Ctl_StudentClassroom_QuestionSentToTheInstructorYou"));

        return RedirectToAction(nameof(Index), new { courseSlug, lectureId = courseLectureId });
    }

    [HttpPost("/student/classroom/reply-question")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReplyQuestion(
        Guid lectureQuestionId,
        Guid courseLectureId,
        string courseSlug,
        string answerText,
        CancellationToken ct)
    {
        var authorName = await currentUser.GetDisplayNameAsync(IsRtl, ct);

        await sender.Send(new ReplyLectureQuestionCommand(
            lectureQuestionId,
            currentUser.UserId ?? string.Empty,
            authorName,
            answerText), ct);

        return RedirectToAction(nameof(Index), new { courseSlug, lectureId = courseLectureId });
    }

    [HttpPost("/student/classroom/report-question")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReportQuestion(
        Guid lectureQuestionId,
        Guid courseLectureId,
        string courseSlug,
        CancellationToken ct)
    {
        await sender.Send(new ReportLectureQuestionCommand(
            lectureQuestionId,
            currentUser.UserId ?? string.Empty), ct);

        Notify(Text("Ctl_StudentClassroom_QuestionReported"));
        return RedirectToAction(nameof(Index), new { courseSlug, lectureId = courseLectureId });
    }

    /// <summary>"Delete" on the student's own question: its replies go with it. Anyone else's question is not found.</summary>
    [HttpPost("/student/classroom/delete-question")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteMyQuestion(
        Guid lectureQuestionId,
        Guid courseLectureId,
        string courseSlug,
        CancellationToken ct)
    {
        await sender.Send(new DeleteMyLectureQuestionCommand(lectureQuestionId), ct);

        Notify(Text("Ctl_StudentClassroom_YourQuestionWasDeleted"), ToastKind.Success);
        return RedirectToAction(nameof(Index), new { courseSlug, lectureId = courseLectureId });
    }

    /// <summary>"Delete" on the student's own reply: the question stays. Anyone else's reply is not found.</summary>
    [HttpPost("/student/classroom/delete-reply")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteMyReply(
        Guid lectureAnswerId,
        Guid courseLectureId,
        string courseSlug,
        CancellationToken ct)
    {
        await sender.Send(new DeleteMyLectureAnswerCommand(lectureAnswerId), ct);

        Notify(Text("Ctl_StudentClassroom_YourReplyWasDeleted"), ToastKind.Success);
        return RedirectToAction(nameof(Index), new { courseSlug, lectureId = courseLectureId });
    }

    [HttpPost("/student/classroom/moderate-question")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ModerateQuestion(
        Guid lectureQuestionId,
        Guid courseLectureId,
        string courseSlug,
        bool hide,
        CancellationToken ct)
    {
        await sender.Send(new ModerateLectureQuestionCommand(
            lectureQuestionId,
            currentUser.UserId ?? string.Empty,
            hide), ct);

        return RedirectToAction(nameof(Index), new { courseSlug, lectureId = courseLectureId });
    }
    [HttpPost("/student/classroom/submit-quiz")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SubmitQuiz(
         Guid courseQuizId,
         string courseSlug,
         Guid activeLectureId,
         Dictionary<Guid, int> answers,
         CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;

        // The attempt limit (Classroom:MaxQuizAttempts) is checked inside SubmitQuizAttemptCommandHandler

        // Grading depends only on this quiz's questions and their values, inside SubmitQuizAttemptCommandHandler; here we accept 0..3 only
        var sanitizedAnswers = (answers ?? new Dictionary<Guid, int>())
            .Where(kv => kv.Value is >= 0 and <= 3)
            .ToDictionary(kv => kv.Key, kv => kv.Value);

        QuizAttemptResult result;
        try
        {
            result = await sender.Send(new SubmitQuizAttemptCommand(
                courseQuizId,
                userId,
                sanitizedAnswers), ct);
        }
        catch (BusinessRuleException ex)
        {
            Notify(IsRtl ? ex.MessageAr : ex.MessageEn, ToastKind.Warning);
            return RedirectToAction(nameof(Index), new { courseSlug, lectureId = activeLectureId });
        }

        var quizKey = (result.Passed, result.CourseCompleted) switch
        {
            (_, true) => "Ctl_StudentClassroom_QuizPassedCourseCompleted",
            (true, _) => "Ctl_StudentClassroom_QuizPassed",
            _ => "Ctl_StudentClassroom_QuizFailed"
        };
        Notify(Text(quizKey, result.ScorePercentage, result.PassingScorePercentage),
            result.Passed ? ToastKind.Success : ToastKind.Warning);

        return RedirectToAction(nameof(Index), new { courseSlug, lectureId = activeLectureId });
    }

    [HttpPost("/student/classroom/submit-project")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SubmitProject(
        Guid enrollmentId,
        string courseSlug,
        Guid activeLectureId,
        string gitHubRepositoryUrl,
        string? studentNotes,
        CancellationToken ct)
    {

        if (!ClassroomSecurityGuard.IsValidGitRepositoryUrl(gitHubRepositoryUrl, out var verifiedRepoUrl))
        {
            Notify(Text("Ctl_StudentClassroom_PleaseProvideAValidHTTPSGitHub"), ToastKind.Warning);
            return RedirectToAction(nameof(Index), new { courseSlug, lectureId = activeLectureId });
        }

        var displayName = await currentUser.GetDisplayNameAsync(IsRtl, ct);

        await sender.Send(new SubmitProjectRepositoryCommand(
            enrollmentId,
            currentUser.UserId ?? string.Empty,
            displayName,
            verifiedRepoUrl,
            studentNotes?.Trim()), ct);

        Notify(Text("Ctl_StudentClassroom_CapstoneRepositorySubmittedToInstructorFor"));

        return RedirectToAction(nameof(Index), new { courseSlug, lectureId = activeLectureId });
    }
}

