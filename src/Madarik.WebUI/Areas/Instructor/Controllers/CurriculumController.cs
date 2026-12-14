// Thin controller: all ownership, validation and progress recalculation logic lives in Commands/Queries in the Application layer.
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Application.Features.Courses.Commands.Curriculum;
using Madarik.Application.Features.Instructors.Queries.GetInstructorCurriculum;
using Madarik.Domain.Common;
using Madarik.WebUI.Areas.Instructor.Models;
using Madarik.WebUI.Models;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Areas.Instructor.Controllers;

public sealed class CurriculumController(
    ISender sender,
    ICurrentUser currentUser) : InstructorBaseController
{
    private string UserId => currentUser.UserId ?? string.Empty;

    [HttpGet("/instructor/curriculum")]
    public async Task<IActionResult> Index(Guid? courseId, CancellationToken ct)
    {
        // A refused form comes back through TempData (post, redirect, get): the URL stays the builder's and a reload shows no stale error.
        if (TempData[BuilderReopen.Key] is string refused)
            ViewData[BuilderReopen.Key] = System.Text.Json.JsonSerializer.Deserialize<BuilderReopen>(refused);
        return View(await BuildPageAsync(courseId, ct));
    }

    [HttpPost("/instructor/curriculum/create-section")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateSection([Bind(Prefix = "Section")] CreateSectionFormViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
            return Reopen(model.CourseId, "section", "add", "", FromModelState());

        await sender.Send(new CreateCourseSectionCommand(model.CourseId, model.TitleEn, model.TitleAr, model.DisplayOrder), ct);
        return await DoneAsync(model.CourseId, Text("Ctl_InstructorCurriculum_SectionAddedToCurriculum"), ct, "add-sec");
    }

    [HttpPost("/instructor/curriculum/update-section")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateSection(Guid courseId, Guid sectionId, string titleEn, string titleAr, int displayOrder, byte[]? rowVersion, CancellationToken ct)
    {
        try
        {
            await sender.Send(new UpdateCourseSectionCommand(sectionId, titleEn ?? "", titleAr ?? "", displayOrder, rowVersion), ct);
        }
        catch (ValidationException refused)
        {
            return Reopen(courseId, "section", "edit", sectionId.ToString(), refused.Errors.SelectMany(e => e.Value));
        }
        return await DoneAsync(courseId, Text("Ctl_InstructorCurriculum_SectionUpdated"), ct, $"m-{sectionId}");
    }

    [HttpPost("/instructor/curriculum/move-lecture")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MoveLecture(Guid courseId, Guid lectureId, MoveDirection direction, byte[]? rowVersion, CancellationToken ct)
    {
        await sender.Send(new MoveLessonCommand(lectureId, direction, rowVersion), ct);
        return MovedTo(courseId, lectureId);
    }

    [HttpPost("/instructor/curriculum/move-section")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MoveSection(Guid courseId, Guid sectionId, MoveDirection direction, byte[]? rowVersion, CancellationToken ct)
    {
        await sender.Send(new MoveSectionCommand(sectionId, direction, rowVersion), ct);
        return MovedTo(courseId, sectionId);
    }

    [HttpPost("/instructor/curriculum/delete-section")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteSection(Guid courseId, Guid sectionId, CancellationToken ct)
    {
        await sender.Send(new DeleteCourseSectionCommand(sectionId), ct);
        return await DoneAsync(courseId, Text("Ctl_InstructorCurriculum_SectionAndItsLecturesRemoved"), ct, "add-sec");
    }

    [HttpPost("/instructor/curriculum/create-lecture")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateLecture([Bind(Prefix = "Lecture")] CreateLectureFormViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
            return Reopen(model.CourseId, "lesson", "add", model.CourseSectionId.ToString(), FromModelState());

        if (!string.IsNullOrWhiteSpace(model.VideoEmbedUrl) && !VideoEmbedAllowlist.IsAllowed(model.VideoEmbedUrl))
            return Reopen(model.CourseId, "lesson", "add", model.CourseSectionId.ToString(),
                [Text("Ctl_InstructorCurriculum_VideoURLMustBeAYouTube")]);

        await sender.Send(new CreateCourseLectureCommand(
            model.CourseSectionId,
            model.TitleEn,
            model.TitleAr,
            model.DurationFormatted,
            model.IsFreePreview,
            model.DisplayOrder,
            model.VideoEmbedUrl), ct);

        return await DoneAsync(model.CourseId, Text("Ctl_InstructorCurriculum_LectureAndVideoStreamAddedTo"), ct, $"add-{model.CourseSectionId}");
    }

    [HttpPost("/instructor/curriculum/update-lecture")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateLecture(
        Guid courseId, Guid lectureId, string titleEn, string titleAr, string durationFormatted,
        string? videoEmbedUrl, bool isFreePreview, byte[]? rowVersion, CancellationToken ct)
    {
        try
        {
            await sender.Send(new UpdateCourseLectureCommand(
                courseId, lectureId, titleEn ?? "", titleAr ?? "", durationFormatted ?? "", videoEmbedUrl, isFreePreview, rowVersion), ct);
        }
        catch (ValidationException refused)
        {
            return Reopen(courseId, "lesson", "edit", lectureId.ToString(), refused.Errors.SelectMany(e => e.Value));
        }

        return await DoneAsync(courseId, Text("Ctl_InstructorCurriculum_LectureUpdated"), ct, $"m-{lectureId}");
    }

    [HttpPost("/instructor/curriculum/delete-lecture")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteLecture(Guid courseId, Guid lectureId, CancellationToken ct)
    {
        await sender.Send(new DeleteCourseLectureCommand(lectureId), ct);
        return await DoneAsync(courseId, Text("Ctl_InstructorCurriculum_LectureDeleted"), ct, "add-sec");
    }

    [HttpPost("/instructor/curriculum/create-quiz-question")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateQuizQuestion(
        Guid courseId, Guid courseSectionId,
        string quizTitleEn, string quizTitleAr,
        string questionTextEn, string questionTextAr,
        string optionA, string optionB, string optionC, string optionD,
        int? correctOptionIndex, CancellationToken ct)
    {
        Result result;
        try
        {
            result = await sender.Send(new AddQuizQuestionToSectionCommand(
                courseSectionId, quizTitleEn, quizTitleAr, questionTextEn, questionTextAr,
                // No answer chosen ("Choose…") is refused by the validator; it used to be read as A.
                optionA, optionB, optionC, optionD, correctOptionIndex ?? -1), ct);
        }
        catch (ValidationException refused)
        {
            return Reopen(courseId, "quiz", "add", courseSectionId.ToString(), refused.Errors.SelectMany(e => e.Value));
        }

        if (!result.IsSuccess)
        {
            // The question stays typed: the form opens again, refilled from what was posted, with the reason.
            return Reopen(courseId, "quiz", "add", courseSectionId.ToString(), [result.ErrorMessage ?? string.Empty]);
        }

        return await DoneAsync(courseId, Text("Ctl_InstructorCurriculum_QuizQuestionAddedToSectionAssessment"), ct, $"m-{courseSectionId}");
    }

    [HttpPost("/instructor/curriculum/update-quiz-question")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateQuizQuestion(
        Guid courseId, Guid questionId, Guid? parentId,
        string questionTextEn, string questionTextAr,
        string optionA, string optionB, string optionC, string optionD,
        int? correctOptionIndex, byte[]? rowVersion, CancellationToken ct)
    {
        try
        {
            await sender.Send(new UpdateQuizQuestionCommand(
                courseId, questionId, questionTextEn ?? "", questionTextAr ?? "",
                optionA ?? "", optionB ?? "", optionC ?? "", optionD ?? "", correctOptionIndex ?? -1, rowVersion), ct);
        }
        catch (ValidationException refused)
        {
            return Reopen(courseId, "question", "edit", questionId.ToString(), refused.Errors.SelectMany(e => e.Value));
        }
        return await DoneAsync(courseId, Text("Ctl_InstructorCurriculum_QuizQuestionUpdated"), ct, parentId is { } sectionOfQuestion ? $"m-{sectionOfQuestion}" : null);
    }

    [HttpPost("/instructor/curriculum/update-quiz-settings")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateQuizSettings(
        Guid courseId, Guid courseSectionId, string quizTitleEn, string quizTitleAr, int? passingScorePercentage, int? cooldownSeconds, byte[]? rowVersion, CancellationToken ct)
    {
        try
        {
            await sender.Send(new UpdateQuizSettingsCommand(
                courseId, courseSectionId, quizTitleEn ?? "", quizTitleAr ?? "", passingScorePercentage ?? 0, cooldownSeconds, rowVersion), ct);
        }
        catch (ValidationException refused)
        {
            return Reopen(courseId, "quizsettings", "edit", courseSectionId.ToString(), refused.Errors.SelectMany(e => e.Value));
        }
        return await DoneAsync(courseId, Text("Ctl_InstructorCurriculum_QuizSettingsUpdated"), ct, $"m-{courseSectionId}");
    }

    [HttpPost("/instructor/curriculum/delete-quiz-question")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteQuizQuestion(Guid courseId, Guid questionId, Guid? parentId, CancellationToken ct)
    {
        await sender.Send(new DeleteQuizQuestionCommand(courseId, questionId), ct);
        return await DoneAsync(courseId, Text("Ctl_InstructorCurriculum_QuizQuestionRemoved"), ct, parentId is { } sectionOfQuestion ? $"m-{sectionOfQuestion}" : null);
    }

    [HttpPost("/instructor/curriculum/create-attachment")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateAttachment(
        Guid courseId, Guid courseLectureId, string titleEn, string titleAr, string fileUrl, CancellationToken ct)
    {
        // The https check and ownership are inside CreateLectureAttachmentCommand (validator + handler)
        try
        {
            await sender.Send(new CreateLectureAttachmentCommand(courseLectureId, titleEn, titleAr, fileUrl ?? ""), ct);
        }
        catch (ValidationException refused)
        {
            return Reopen(courseId, "file", "add", courseLectureId.ToString(), refused.Errors.SelectMany(e => e.Value));
        }
        return await DoneAsync(courseId, Text("Ctl_InstructorCurriculum_ResourceAttachmentLinkedToLecture"), ct);
    }

    [HttpPost("/instructor/curriculum/delete-attachment")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAttachment(Guid courseId, Guid attachmentId, Guid? parentId, CancellationToken ct)
    {
        await sender.Send(new DeleteLectureAttachmentCommand(courseId, attachmentId), ct);
        return await DoneAsync(courseId, Text("Ctl_InstructorCurriculum_LectureAttachmentRemoved"), ct, parentId is { } lessonOfFile ? $"m-{lessonOfFile}" : null);
    }

    // ───────────── Helpers ─────────────

    private async Task<InstructorCurriculumPageViewModel> BuildPageAsync(Guid? courseId, CancellationToken ct)
    {
        var data = await sender.Send(new GetInstructorCurriculumQuery(UserId, courseId), ct);
        return new InstructorCurriculumPageViewModel(data.MyCourses, data.ActiveCourse) { CanCreateCourses = data.HasProfile };
    }

    /// <summary>Any curriculum change changes the public course page, so the public cache is cleared.</summary>
    private Task<IActionResult> DoneAsync(Guid courseId, string notice, CancellationToken ct, string? focus = null)
    {
        Notify(notice);
        // "focus" names the element that gets keyboard focus again after the redirect (Scripts/builder.js): the add button that
        // opened the form, or the edited row's menu button, so a keyboard user does not start again from the top of the page.
        return Task.FromResult<IActionResult>(RedirectToAction(nameof(Index), new { courseId, focus }));
    }

    /// <summary>
    /// A moved row: the page shows the new order, marks the row, announces its position and puts focus back on its "More actions"
    /// button (Scripts/builder.js reads <c>moved</c>). No toast: the live region says it.
    /// </summary>
    private RedirectToActionResult MovedTo(Guid courseId, Guid movedId)
        => RedirectToAction(nameof(Index), new { courseId, moved = movedId });

    /// <summary>
    /// A refused form: redirect back to the builder and let Scripts/builder.js open the same form where it was, refilled with what
    /// was typed and with the reasons (<see cref="BuilderReopen"/>, carried in TempData). Nothing is lost, no other form on the
    /// page is touched and the address is the builder's, not the POST path.
    /// </summary>
    private IActionResult Reopen(Guid courseId, string kind, string mode, string owner, IEnumerable<string> reasons)
    {
        var typed = Request.Form.Keys
            .Where(k => !k.StartsWith("__", StringComparison.Ordinal) && !k.EndsWith("rowVersion", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(k => k, k => Request.Form[k].ToString(), StringComparer.OrdinalIgnoreCase);
        TempData[BuilderReopen.Key] = System.Text.Json.JsonSerializer.Serialize(new BuilderReopen(kind, mode, owner, typed,
            reasons.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct().ToList()));
        return RedirectToAction(nameof(Index), new { courseId });
    }

    private IEnumerable<string> FromModelState()
        => ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage);
}
