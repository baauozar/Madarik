using Madarik.Application.Features.Student;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

public sealed class StudentNoteEditingTests
{
    private static TestUser User(string id) => new(id, AppRoles.Student) { Email = $"{id}@test", DisplayName = id };

    private static AppDbContext NewDb()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Notes_{Guid.NewGuid():N}").Options);

    private static async Task<StudentLectureNote> SeedNoteAsync(AppDbContext db, string owner)
    {
        var note = new StudentLectureNote(Guid.CreateVersion7(), owner, 42, "first draft");
        db.StudentLectureNotes.Add(note);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return note;
    }

    [Fact]
    public async Task AStudent_CanRewriteTheirOwnNote_KeepingItsTimestamp()
    {
        await using var db = NewDb();
        var note = await SeedNoteAsync(db, "student-a");

        var changed = await new UpdateMyNoteCommandHandler(db, User("student-a"))
            .Handle(new UpdateMyNoteCommand(note.Id, "  better wording  "), default);

        Assert.True(changed);
        var saved = await db.StudentLectureNotes.AsNoTracking().SingleAsync();
        Assert.Equal("better wording", saved.NoteContent);
        Assert.Equal(42, saved.VideoTimestampSeconds);
    }

    [Fact]
    public async Task AStudent_CannotRewriteAnotherStudentsNote()
    {
        await using var db = NewDb();
        var note = await SeedNoteAsync(db, "student-a");

        var changed = await new UpdateMyNoteCommandHandler(db, User("student-b"))
            .Handle(new UpdateMyNoteCommand(note.Id, "hijacked"), default);

        Assert.False(changed);
        Assert.Equal("first draft", (await db.StudentLectureNotes.AsNoTracking().SingleAsync()).NoteContent);
    }

    [Fact]
    public void AnEmptyOrOverlongRewrite_IsRejectedByTheValidator()
    {
        var validator = new UpdateMyNoteCommandValidator();

        Assert.False(validator.Validate(new UpdateMyNoteCommand(Guid.CreateVersion7(), "")).IsValid);
        Assert.False(validator.Validate(new UpdateMyNoteCommand(Guid.CreateVersion7(), new string('x', StudentLectureNote.MaxContentLength + 1))).IsValid);
        Assert.True(validator.Validate(new UpdateMyNoteCommand(Guid.CreateVersion7(), "fine")).IsValid);
    }
}
