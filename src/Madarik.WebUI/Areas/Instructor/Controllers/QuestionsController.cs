using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Application.Features.Instructors;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Areas.Instructor.Controllers;

public sealed class QuestionsController(
    ICurrentUser currentUser,
    ISender sender) : InstructorBaseController
{
    [HttpGet("/instructor/questions")]
    public async Task<IActionResult> Index(string filter = "unresolved", CancellationToken ct = default)
    {
        return View(await sender.Send(new GetInstructorQuestionsInboxQuery(filter), ct));
    }

    [HttpPost("/instructor/questions/reply")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reply(
        Guid lectureQuestionId,
        string answerText,
        string filter = "unresolved",
        CancellationToken ct = default)
    {
        var authorName = await currentUser.GetDisplayNameAsync(IsRtl, ct);

        await sender.Send(new ReplyLectureQuestionCommand(
            lectureQuestionId,
            currentUser.UserId ?? string.Empty,
            authorName,
            answerText), ct);

        Notify(Text("Ctl_InstructorQuestions_InstructorReplyPostedAndQuestionMarked"));

        return RedirectToAction(nameof(Index), new { filter });
    }

    [HttpPost("/instructor/questions/moderate")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Moderate(
        Guid lectureQuestionId,
        bool hide,
        string filter = "unresolved",
        CancellationToken ct = default)
    {

        await sender.Send(new ModerateLectureQuestionCommand(
            lectureQuestionId,
            currentUser.UserId ?? string.Empty,
            hide), ct);

        Notify(hide
            ? Text("Ctl_InstructorQuestions_QuestionHiddenFromClassroom")
            : Text("Ctl_InstructorQuestions_QuestionRestoredToClassroom"));

        return RedirectToAction(nameof(Index), new { filter });
    }
}
