using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Domain.Entities;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Classroom.Commands;

public sealed record CreateStudentLectureNoteCommand(
    Guid CourseLectureId,
    string StudentUserId,
    int VideoTimestampSeconds,
    string NoteContent) : ICommand<Guid>;

public sealed class CreateStudentLectureNoteCommandValidator : AbstractValidator<CreateStudentLectureNoteCommand>
{
    public CreateStudentLectureNoteCommandValidator()
    {
        RuleFor(x => x.CourseLectureId).NotEqual(Guid.Empty);
        RuleFor(x => x.StudentUserId).NotEmpty();
        RuleFor(x => x.NoteContent).NotEmpty().MaximumLength(StudentLectureNote.MaxContentLength);
    }
}

/// <summary>Returns the new note's id, or <see cref="Guid.Empty"/> when the same note was just saved (a repeated post).</summary>
public sealed class CreateStudentLectureNoteCommandHandler(
    IAppDbContext dbContext,
    IClassroomAccess classroomAccess,
    IRequestThrottle throttle,
    IRepeatedPostKeyHasher repeatKeys)
    : ICommandHandler<CreateStudentLectureNoteCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateStudentLectureNoteCommand request, CancellationToken ct)
    {
        // 3.1 Enforce enrollment in the course that owns CourseLectureId
        await classroomAccess.EnsureEnrolledByLectureAsync(request.StudentUserId, request.CourseLectureId, ct);

        var seconds = Math.Clamp(request.VideoTimestampSeconds, 0, 14_400);
        var note = new StudentLectureNote(request.CourseLectureId, request.StudentUserId, seconds, request.NoteContent);

        var key = RepeatedPost.Key(repeatKeys, "note", request.StudentUserId,
            request.CourseLectureId.ToString("N"), seconds.ToString(System.Globalization.CultureInfo.InvariantCulture), request.NoteContent);
        var saved = await RepeatedPost.SaveOnceAsync(throttle, key, async () =>
        {
            await dbContext.StudentLectureNotes.AddAsync(note, ct);
            await dbContext.SaveChangesAsync(ct);
        }, ct);
        return saved ? note.Id : Guid.Empty;
    }
}

public sealed record DeleteStudentLectureNoteCommand(
    Guid NoteId,
    string StudentUserId) : ICommand<bool>;

public sealed class DeleteStudentLectureNoteCommandValidator : AbstractValidator<DeleteStudentLectureNoteCommand>
{
    public DeleteStudentLectureNoteCommandValidator()
    {
        RuleFor(x => x.NoteId).NotEqual(Guid.Empty);
        RuleFor(x => x.StudentUserId).NotEmpty();
    }
}

public sealed class DeleteStudentLectureNoteCommandHandler(IAppDbContext dbContext)
    : ICommandHandler<DeleteStudentLectureNoteCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteStudentLectureNoteCommand request, CancellationToken ct)
    {
        var note = await dbContext.StudentLectureNotes
            .FirstOrDefaultAsync(n => n.Id == request.NoteId && n.StudentUserId == request.StudentUserId, ct);

        if (note is null)
            throw new NotFoundException(nameof(StudentLectureNote), request.NoteId);

        note.MarkDeleted();
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}
