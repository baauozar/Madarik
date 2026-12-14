using System.Text;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Blog.Commands.CreateBlogComment;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Application.Features.LeadsAndContact.Commands.CreateContactMessage;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Caching;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Security;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// A double click posts a note, question, blog comment or contact message twice (the submit-once guard loads after
/// first paint). The second identical post within 10 seconds is the first one again: no second row, and no error, so
/// the page shows the same success answer. A different text, or the same text after the window, is a new post.
/// </summary>
public sealed class RepeatedPostsSaveOnceTests
{
    private const string Student = "student";

    private sealed record Seeded(AppDbContext Db, CourseLecture Lecture, BlogPost Post, FakeTimeProvider Clock, DistributedRequestThrottle Throttle);

    private static async Task<Seeded> SeedAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Repeat_{Guid.NewGuid():N}").Options);
        var category = new Category("Eng", "هندسة", "eng");
        var owner = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", null, "owner");
        var course = new Course("Course", "دورة", "course", "Valid description.", "وصف صالح للدورة.",
            0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, owner.Id, false, 0, 60, CourseStatus.Published);
        var section = new CourseSection(course.Id, "S", "ق", 1);
        var lecture = new CourseLecture(section.Id, "L", "د", "05:00", 1);
        var post = new BlogPost("Post", "مقال", "post", "Excerpt", "مقتطف", "<p>x</p>", "<p>س</p>", "/c.jpg", category.Id, "Author");
        db.AddRange(category, owner, course, section, lecture, post, new Enrollment(Student, course.Id));
        await db.SaveChangesAsync();

        var clock = TestClock.New();
        var throttle = new DistributedRequestThrottle(
            new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())),
            clock, NullLogger<DistributedRequestThrottle>.Instance);
        return new Seeded(db, lecture, post, clock, throttle);
    }

    private static ClassroomAccessService Access(AppDbContext db) => new(db, TestUser.Student(Student));

    [Fact]
    public async Task ANote_PostedTwice_IsSavedOnce_UntilTheWindowPasses()
    {
        var s = await SeedAsync();
        var handler = new CreateStudentLectureNoteCommandHandler(s.Db, Access(s.Db), s.Throttle, TestRepeatKeys.Instance);
        var note = new CreateStudentLectureNoteCommand(s.Lecture.Id, Student, 90, "Remember the index order");

        var first = await handler.Handle(note, default);
        var repeat = await handler.Handle(note, default);
        await handler.Handle(note with { NoteContent = "A different note" }, default);

        Assert.NotEqual(Guid.Empty, first);
        Assert.Equal(Guid.Empty, repeat);
        Assert.Equal(2, await s.Db.StudentLectureNotes.CountAsync());

        s.Clock.Advance(RepeatedPost.Window + TimeSpan.FromSeconds(1));
        await handler.Handle(note, default);
        Assert.Equal(3, await s.Db.StudentLectureNotes.CountAsync());
    }

    [Fact]
    public async Task AQuestion_PostedTwice_IsSavedOnce()
    {
        var s = await SeedAsync();
        var handler = new AskLectureQuestionCommandHandler(s.Db, Access(s.Db), s.Throttle, TestRepeatKeys.Instance);
        var question = new AskLectureQuestionCommand(s.Lecture.Id, Student, "Student", 30, "Why is the index scanned here?");

        var first = await handler.Handle(question, default);
        var repeat = await handler.Handle(question, default);

        Assert.NotEqual(Guid.Empty, first.QuestionId);
        Assert.Equal(Guid.Empty, repeat.QuestionId);
        Assert.Equal(1, await s.Db.LectureQuestions.CountAsync());
    }

    [Fact]
    public async Task ABlogComment_PostedTwice_IsSavedOnce()
    {
        var s = await SeedAsync();
        var handler = new CreateBlogCommentCommandHandler(s.Db, s.Throttle, TestRepeatKeys.Instance);
        var comment = new CreateBlogCommentCommand(s.Post.Id, "Reader", "reader@example.com", "Very useful, thank you.", null);

        await handler.Handle(comment, default);
        await handler.Handle(comment with { Email = "READER@example.com " }, default);   // the same sender, typed differently
        await handler.Handle(comment with { Email = "someone@example.com" }, default);   // another sender

        Assert.Equal(2, await s.Db.BlogComments.CountAsync());
    }

    [Fact]
    public async Task AContactMessage_PostedTwice_IsSavedOnce()
    {
        var s = await SeedAsync();
        var handler = new CreateContactMessageCommandHandler(s.Db, s.Throttle, TestRepeatKeys.Instance);
        var message = new CreateContactMessageCommand("Sara", "", "sara@example.com", "Refund", "Please refund my last order.");

        await handler.Handle(message, default);
        await handler.Handle(message, default);
        await handler.Handle(message with { Subject = "Another subject" }, default);

        Assert.Equal(2, await s.Db.ContactMessages.CountAsync());
    }

    [Fact]
    public async Task AContactMessage_WithADifferentNameOrPhone_IsNotARepeat()
    {
        var s = await SeedAsync();
        var handler = new CreateContactMessageCommandHandler(s.Db, s.Throttle, TestRepeatKeys.Instance);
        var message = new CreateContactMessageCommand("Sara", "", "sara@example.com", "Refund", "Please refund my last order.");

        await handler.Handle(message, default);
        await handler.Handle(message with { FullName = "Sara Ahmed" }, default);
        await handler.Handle(message with { Phone = "0500000000" }, default);

        Assert.Equal(3, await s.Db.ContactMessages.CountAsync());
    }

    [Fact]
    public void TheKey_IsAKeyedHash_ThatNeverHoldsTheText()
    {
        string[] content = ["Sara", "0500000000", "Refund", "Please refund my last order."];
        var key = RepeatedPost.Key(TestRepeatKeys.Instance, "contact", "sara@example.com", content);

        Assert.StartsWith("repeat:contact:", key, StringComparison.Ordinal);
        foreach (var text in content.Append("sara@example.com"))
            Assert.DoesNotContain(text, key, StringComparison.OrdinalIgnoreCase);

        // Keyed: under another secret the same post gives another key, so a guess cannot be checked without the secret.
        var otherSecret = new RepeatedPostKeyHasher(Encoding.UTF8.GetBytes("another-signing-secret-of-32-chars-plus"));
        Assert.NotEqual(key, RepeatedPost.Key(otherSecret, "contact", "sara@example.com", content));
    }
}
