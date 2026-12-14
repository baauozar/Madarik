// The student's notebook: view/search, Markdown export, edit, delete. Every query is limited to the current user.
using System.Text;
using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Student;

public sealed record StudentNoteDto(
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

public sealed record GetMyNotesQuery(string? Search = null) : IQuery<IReadOnlyList<StudentNoteDto>>;

public sealed record ExportMyNotesMarkdownQuery : IQuery<string>;

public sealed record DeleteMyNoteCommand(Guid NoteId) : ICommand<bool>;

/// <summary>Rewrites the text of a note owned by the current student; false if it is not theirs.</summary>
public sealed record UpdateMyNoteCommand(Guid NoteId, string NoteContent) : ICommand<bool>;

internal static class StudentNotesData
{
    public static IQueryable<Domain.Entities.StudentLectureNote> Mine(IAppDbContext db, string userId)
        => db.StudentLectureNotes
            .AsNoTracking()
            .Where(n => n.StudentUserId == userId &&
                        n.CourseLecture != null &&
                        n.CourseLecture.CourseSection != null &&
                        n.CourseLecture.CourseSection.Course != null);

    public static string FormatTimestamp(int seconds)
    {
        return Madarik.Domain.Common.ClockText.FromSeconds(seconds);
    }
}

public sealed class GetMyNotesQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetMyNotesQuery, IReadOnlyList<StudentNoteDto>>
{
    /// <summary>The latest notes on the page; search reaches the older ones, and the (Markdown) export takes them all.</summary>
    public const int MaxShown = 500;

    public async ValueTask<IReadOnlyList<StudentNoteDto>> Handle(GetMyNotesQuery request, CancellationToken ct)
    {
        var query = StudentNotesData.Mine(dbContext, currentUser.UserId ?? string.Empty);

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var term = request.Search.Trim();
            query = query.Where(n =>
                n.NoteContent.Contains(term) ||
                n.CourseLecture!.TitleEn.Contains(term) ||
                n.CourseLecture.TitleAr.Contains(term));
        }

        var raw = await query
            .OrderByDescending(n => n.CreatedAtUtc)
            .Take(MaxShown)
            .Select(n => new
            {
                n.Id,
                n.CourseLectureId,
                CourseSlug = n.CourseLecture!.CourseSection!.Course!.Slug,
                CourseTitleEn = n.CourseLecture.CourseSection.Course.TitleEn,
                CourseTitleAr = n.CourseLecture.CourseSection.Course.TitleAr,
                LectureTitleEn = n.CourseLecture.TitleEn,
                LectureTitleAr = n.CourseLecture.TitleAr,
                n.VideoTimestampSeconds,
                n.NoteContent,
                n.CreatedAtUtc
            })
            .ToListAsync(ct);

        return raw.Select(n => new StudentNoteDto(
            n.Id, n.CourseLectureId, n.CourseSlug, n.CourseTitleEn, n.CourseTitleAr,
            n.LectureTitleEn, n.LectureTitleAr, Math.Max(0, n.VideoTimestampSeconds),
            StudentNotesData.FormatTimestamp(n.VideoTimestampSeconds), n.NoteContent, n.CreatedAtUtc)).ToList();
    }
}

public sealed class ExportMyNotesMarkdownQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : IQueryHandler<ExportMyNotesMarkdownQuery, string>
{
    public async ValueTask<string> Handle(ExportMyNotesMarkdownQuery request, CancellationToken ct)
    {
        var notes = await StudentNotesData.Mine(dbContext, currentUser.UserId ?? string.Empty)
            .OrderBy(n => n.CourseLecture!.CourseSection!.Course!.TitleEn)
            .ThenBy(n => n.CourseLecture!.DisplayOrder)
            .ThenBy(n => n.VideoTimestampSeconds)
            .Select(n => new
            {
                CourseTitleEn = n.CourseLecture!.CourseSection!.Course!.TitleEn,
                CourseTitleAr = n.CourseLecture.CourseSection.Course.TitleAr,
                LectureTitleEn = n.CourseLecture.TitleEn,
                LectureTitleAr = n.CourseLecture.TitleAr,
                n.VideoTimestampSeconds,
                n.NoteContent
            })
            .ToListAsync(ct);

        var sb = new StringBuilder();
        sb.AppendLine("# دفتر ملاحظاتي في مَدارِك | Madarik study notes");
        sb.AppendLine($"*Exported on: {timeProvider.GetUtcNow():yyyy-MM-dd HH:mm} UTC*");
        sb.AppendLine();

        foreach (var courseGroup in notes.GroupBy(x => new { x.CourseTitleEn, x.CourseTitleAr }))
        {
            sb.AppendLine($"## {courseGroup.Key.CourseTitleEn} | {courseGroup.Key.CourseTitleAr}");
            sb.AppendLine();
            foreach (var lecGroup in courseGroup.GroupBy(x => new { x.LectureTitleEn, x.LectureTitleAr }))
            {
                sb.AppendLine($"### {lecGroup.Key.LectureTitleEn} ({lecGroup.Key.LectureTitleAr})");
                foreach (var item in lecGroup)
                    sb.AppendLine($"- **`[{StudentNotesData.FormatTimestamp(item.VideoTimestampSeconds)}]`** {item.NoteContent}");
                sb.AppendLine();
            }
        }

        return sb.ToString();
    }
}

public sealed class DeleteMyNoteCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : ICommandHandler<DeleteMyNoteCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteMyNoteCommand request, CancellationToken ct)
    {
        var uid = currentUser.UserId ?? string.Empty;
        var note = await dbContext.StudentLectureNotes.FirstOrDefaultAsync(n => n.Id == request.NoteId && n.StudentUserId == uid, ct);
        if (note is null)
            return false;

        note.MarkDeleted();
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

public sealed class UpdateMyNoteCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : ICommandHandler<UpdateMyNoteCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateMyNoteCommand request, CancellationToken ct)
    {
        var uid = currentUser.UserId ?? string.Empty;
        var note = await dbContext.StudentLectureNotes.FirstOrDefaultAsync(n => n.Id == request.NoteId && n.StudentUserId == uid, ct);
        if (note is null)
            return false;

        note.Rewrite(request.NoteContent);
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

public sealed class UpdateMyNoteCommandValidator : AbstractValidator<UpdateMyNoteCommand>
{
    public UpdateMyNoteCommandValidator()
    {
        RuleFor(x => x.NoteId).Id();
        RuleFor(x => x.NoteContent).NotEmpty().MaximumLength(Domain.Entities.StudentLectureNote.MaxContentLength);
    }
}

public sealed class DeleteMyNoteCommandValidator : AbstractValidator<DeleteMyNoteCommand>
{ public DeleteMyNoteCommandValidator() => RuleFor(x => x.NoteId).Id(); }

public sealed class GetMyNotesQueryValidator : AbstractValidator<GetMyNotesQuery>
{ public GetMyNotesQueryValidator() => RuleFor(x => x.Search!).MaximumLength(Guards.MaxSearch); }
