using System.Text;
using Madarik.Application.Features.Student;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Areas.Student.Controllers;

public sealed record StudentNoteListItemViewModel(
    Guid NoteId,
    Guid CourseLectureId,
    string CourseSlug,
    string CourseTitleEn,
    string CourseTitleAr,
    string LectureTitleEn,
    string LectureTitleAr,
    int VideoTimestampSeconds,
    string FormattedTimestamp,
    string NoteContent,
    DateTime CreatedAtUtc);

public sealed class NotesController(ISender sender) : StudentBaseController
{
    [HttpGet("/student/notes")]
    public async Task<IActionResult> Index(string? q, CancellationToken ct)
    {
        var notes = await sender.Send(new GetMyNotesQuery(q), ct);
        var items = notes.Select(n => new StudentNoteListItemViewModel(
            n.NoteId, n.CourseLectureId, n.CourseSlug, n.CourseTitleEn, n.CourseTitleAr,
            n.LectureTitleEn, n.LectureTitleAr, n.VideoTimestampSeconds, n.FormattedTimestamp,
            n.NoteContent, n.CreatedAtUtc)).ToList();

        ViewData["SearchQuery"] = q;
        return View(items);
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]   // personal data: never kept by a browser or proxy cache
    [HttpGet("/student/notes/export-markdown")]
    public async Task<IActionResult> ExportMarkdown(CancellationToken ct)
    {
        var markdown = await sender.Send(new ExportMyNotesMarkdownQuery(), ct);
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(markdown)).ToArray();
        return File(bytes, "text/markdown; charset=utf-8", $"madarik-study-notes-{UtcNow:yyyyMMdd}.md");
    }

    [HttpPost("/student/notes/update")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(Guid noteId, string? noteContent, CancellationToken ct)
    {
        if (await sender.Send(new UpdateMyNoteCommand(noteId, noteContent?.Trim() ?? string.Empty), ct))
            Notify(Text("Ctl_StudentNotes_StudyNoteUpdated"));

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/student/notes/delete")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid noteId, CancellationToken ct)
    {
        if (await sender.Send(new DeleteMyNoteCommand(noteId), ct))
            Notify(Text("Ctl_StudentNotes_StudyNoteDeleted"));

        return RedirectToAction(nameof(Index));
    }
}
