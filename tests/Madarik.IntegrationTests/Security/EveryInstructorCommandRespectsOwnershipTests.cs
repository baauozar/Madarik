using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Application.Features.Courses.Commands.Curriculum;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// An instructor must never change another instructor's course content, and any instructor edit to a published
/// course sends it back to review. A text scan (CurriculumEditsAlwaysGoBackToReviewTests) only proves the call is written;
/// this runs every instructor command three ways: as another instructor (exactly NotFoundException, nothing saved), as the
/// owner (the published course goes back to PendingReview) and as an admin (the course stays published).
/// </summary>
public sealed class EveryInstructorCommandRespectsOwnershipTests
{
    private const string Owner = "owner-user";
    private const string Stranger = "stranger-user";
    private const string Student = "student-user";

    public sealed record Ids(Guid Course, Guid Section, Guid Lecture, Guid SecondLecture, Guid QuizQuestion, Guid Attachment, Guid Question);

    private delegate Task Act(AppDbContext db, TestUser user, Ids ids);

    /// <summary>Commands that change course content: refused for a stranger, and send a published course back to review.</summary>
    private static readonly Dictionary<string, Act> ContentCommands = new()
    {
        ["CreateSection"] = async (db, u, i) => await new CreateCourseSectionCommandHandler(db, u).Handle(new CreateCourseSectionCommand(i.Course, "New", "جديد", 2), default),
        ["UpdateSection"] = async (db, u, i) => await new UpdateCourseSectionCommandHandler(db, u).Handle(new UpdateCourseSectionCommand(i.Section, "Renamed", "معدّل", 1, null), default),
        ["DeleteSection"] = async (db, u, i) => await new DeleteCourseSectionCommandHandler(db, u, TestCompletion.For(db)).Handle(new DeleteCourseSectionCommand(i.Section), default),
        ["CreateLecture"] = async (db, u, i) => await new CreateCourseLectureCommandHandler(db, u, TestCompletion.For(db)).Handle(new CreateCourseLectureCommand(i.Section, "New", "جديد", "05:00", false, 3), default),
        ["UpdateLecture"] = async (db, u, i) => await new UpdateCourseLectureCommandHandler(db, u).Handle(new UpdateCourseLectureCommand(i.Course, i.Lecture, "Renamed", "معدّل", "06:00", null, false, null), default),
        ["MoveLesson"] = async (db, u, i) => await new MoveLessonCommandHandler(db, u).Handle(new MoveLessonCommand(i.Lecture, MoveDirection.Down, null), default),
        ["MoveSection"] = async (db, u, i) => await new MoveSectionCommandHandler(db, u).Handle(new MoveSectionCommand(i.Section, MoveDirection.Down, null), default),
        ["DeleteLecture"] = async (db, u, i) => await new DeleteCourseLectureCommandHandler(db, u, TestCompletion.For(db)).Handle(new DeleteCourseLectureCommand(i.Lecture), default),
        ["AddQuizQuestion"] = async (db, u, i) => await new AddQuizQuestionToSectionCommandHandler(db, u).Handle(
            new AddQuizQuestionToSectionCommand(i.Section, "Quiz", "اختبار", "Q2", "س2", "a", "b", "c", "d", 0), default),
        ["DeleteQuizQuestion"] = async (db, u, i) => await new DeleteQuizQuestionCommandHandler(db, u).Handle(new DeleteQuizQuestionCommand(i.Course, i.QuizQuestion), default),
        ["UpdateQuizQuestion"] = async (db, u, i) => await new UpdateQuizQuestionCommandHandler(db, u).Handle(
            new UpdateQuizQuestionCommand(i.Course, i.QuizQuestion, "Changed", "تغيّر", "w", "x", "y", "z", 2, null), default),
        ["UpdateQuizSettings"] = async (db, u, i) => await new UpdateQuizSettingsCommandHandler(db, u).Handle(
            new UpdateQuizSettingsCommand(i.Course, i.Section, "Renamed quiz", "اختبار جديد", 90, null, null), default),
        ["CreateAttachment"] = async (db, u, i) => await new CreateLectureAttachmentCommandHandler(db, u, new ClassroomAccessService(db, u)).Handle(
            new CreateLectureAttachmentCommand(i.Lecture, "Slides", "شرائح", "https://github.com/owner/slides"), default),
        ["DeleteAttachment"] = async (db, u, i) => await new DeleteLectureAttachmentCommandHandler(db, u).Handle(new DeleteLectureAttachmentCommand(i.Course, i.Attachment), default),
    };

    /// <summary>Commands on the lesson questions of a course: refused for a stranger; they do not change course content.</summary>
    private static readonly Dictionary<string, Act> QuestionCommands = new()
    {
        ["ModerateQuestion"] = async (db, u, i) => await new ModerateLectureQuestionCommandHandler(db, new ClassroomAccessService(db, u)).Handle(
            new ModerateLectureQuestionCommand(i.Question, u.UserId!, true), default),
        ["ReplyToQuestion"] = async (db, u, i) => await new ReplyLectureQuestionCommandHandler(db, new ClassroomAccessService(db, u), new CountingNotifications()).Handle(
            new ReplyLectureQuestionCommand(i.Question, u.UserId!, "Teacher", "An answer"), default),
        ["ReportQuestion"] = async (db, u, i) => await new ReportLectureQuestionCommandHandler(db, new ClassroomAccessService(db, u)).Handle(
            new ReportLectureQuestionCommand(i.Question, u.UserId!), default),
    };

    public static TheoryData<string> ContentCommandNames => [.. ContentCommands.Keys];
    public static TheoryData<string> EveryCommandName => [.. ContentCommands.Keys, .. QuestionCommands.Keys];

    private static Act Find(string name) => ContentCommands.TryGetValue(name, out var act) ? act : QuestionCommands[name];

    private static async Task<(DbContextOptions<AppDbContext> Options, Ids Ids)> ArrangeAsync()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Ownership_{Guid.NewGuid():N}").Options;
        await using var db = new AppDbContext(options);

        var owner = new InstructorProfile("Owner", "المالك", "T", "ل", "B", "ن", "B", "ن", null, Owner);
        var stranger = new InstructorProfile("Stranger", "غريب", "T", "ل", "B", "ن", "B", "ن", null, Stranger);
        var category = new Category("Engineering", "الهندسة", "engineering");
        var course = new Course("Owned course", "دورة مملوكة", "owned-course", "Valid description here.", "وصف صالح هنا.",
            10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, owner.Id, false, 0, 120, CourseStatus.Published);
        var strangersCourse = new Course("Stranger course", "دورة الغريب", "stranger-course", "Valid description here.", "وصف صالح هنا.",
            10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, stranger.Id, false, 0, 120, CourseStatus.Published);
        var section = new CourseSection(course.Id, "Section", "قسم", 1);
        var sectionTwo = new CourseSection(course.Id, "Section two", "القسم الثاني", 2);   // so a section can move
        var lecture = new CourseLecture(section.Id, "Lesson one", "الدرس الأول", "05:00", 1, false);
        var second = new CourseLecture(section.Id, "Lesson two", "الدرس الثاني", "05:00", 2, false);
        var quiz = new CourseQuiz(section.Id, "Quiz", "اختبار");
        var quizQuestion = new QuizQuestion(quiz.Id, "Q1", "س1", "a", "b", "c", "d", 0);
        var attachment = new LectureAttachment(lecture.Id, "Notes", "ملاحظات", "https://github.com/owner/notes");
        var enrollment = new Enrollment(Student, "Student", course.Id);
        var question = new LectureQuestion(lecture.Id, Student, "Student", 10, "Why is this so?");

        db.AddRange(owner, stranger, category, course, strangersCourse, section, sectionTwo, lecture, second, quiz, quizQuestion, attachment, enrollment, question);
        await db.SaveChangesAsync();
        return (options, new Ids(course.Id, section.Id, lecture.Id, second.Id, quizQuestion.Id, attachment.Id, question.Id));
    }

    /// <summary>Everything a command could change in the owned course, read from a fresh context.</summary>
    private static async Task<string> SnapshotAsync(DbContextOptions<AppDbContext> options, Guid courseId)
    {
        await using var db = new AppDbContext(options);
        var course = await db.Courses.IgnoreQueryFilters().AsNoTracking().SingleAsync(c => c.Id == courseId);
        var sections = await db.CourseSections.IgnoreQueryFilters().AsNoTracking().Where(s => s.CourseId == courseId)
            .OrderBy(s => s.Id).Select(s => $"{s.Id}:{s.TitleEn}:{s.DisplayOrder}:{s.IsDeleted}").ToListAsync();
        var sectionIds = await db.CourseSections.IgnoreQueryFilters().Where(s => s.CourseId == courseId).Select(s => s.Id).ToListAsync();
        var lectures = await db.CourseLectures.IgnoreQueryFilters().AsNoTracking().Where(l => sectionIds.Contains(l.CourseSectionId))
            .OrderBy(l => l.Id).Select(l => $"{l.Id}:{l.TitleEn}:{l.DisplayOrder}:{l.DurationFormatted}:{l.IsDeleted}").ToListAsync();
        var quizQuestions = await db.QuizQuestions.IgnoreQueryFilters().AsNoTracking()
            .OrderBy(q => q.Id).Select(q => $"{q.Id}:{q.IsDeleted}:{q.QuestionTextEn}:{q.OptionA}:{q.CorrectOptionIndex}").ToListAsync();
        var quizzes = await db.CourseQuizzes.IgnoreQueryFilters().AsNoTracking()
            .OrderBy(z => z.Id).Select(z => $"{z.Id}:{z.TitleEn}:{z.PassingScorePercentage}").ToListAsync();
        var attachments = await db.LectureAttachments.IgnoreQueryFilters().AsNoTracking()
            .OrderBy(a => a.Id).Select(a => $"{a.Id}:{a.IsDeleted}").ToListAsync();
        var questions = await db.LectureQuestions.IgnoreQueryFilters().AsNoTracking()
            .OrderBy(q => q.Id).Select(q => $"{q.Id}:{q.IsHidden}:{q.IsResolved}:{q.IsReported}").ToListAsync();
        var answers = await db.LectureAnswers.IgnoreQueryFilters().CountAsync();
        return string.Join("|", [course.Status.ToString(), .. sections, .. lectures, .. quizQuestions, .. quizzes, .. attachments, .. questions, $"answers:{answers}"]);
    }

    [Theory]
    [MemberData(nameof(EveryCommandName))]
    public async Task AnotherInstructor_IsToldNotFound_AndNothingChanges(string command)
    {
        var (options, ids) = await ArrangeAsync();
        var before = await SnapshotAsync(options, ids.Course);

        await using (var db = new AppDbContext(options))
            await Assert.ThrowsAsync<NotFoundException>(() => Find(command)(db, TestUser.Instructor(Stranger), ids));

        Assert.Equal(before, await SnapshotAsync(options, ids.Course));
    }

    [Theory]
    [MemberData(nameof(ContentCommandNames))]
    public async Task TheOwnersEdit_SendsThePublishedCourseBackToReview(string command)
    {
        var (options, ids) = await ArrangeAsync();

        await using (var db = new AppDbContext(options))
            await ContentCommands[command](db, TestUser.Instructor(Owner), ids);

        await using var check = new AppDbContext(options);
        Assert.Equal(CourseStatus.PendingReview, (await check.Courses.AsNoTracking().SingleAsync(c => c.Id == ids.Course)).Status);
    }

    [Theory]
    [MemberData(nameof(ContentCommandNames))]
    public async Task AnAdminsEdit_LeavesTheCoursePublished(string command)
    {
        var (options, ids) = await ArrangeAsync();

        await using (var db = new AppDbContext(options))
            await ContentCommands[command](db, TestUser.Admin(), ids);

        await using var check = new AppDbContext(options);
        Assert.Equal(CourseStatus.Published, (await check.Courses.AsNoTracking().SingleAsync(c => c.Id == ids.Course)).Status);
    }

    [Fact]
    public void EveryCurriculumAndQuestionCommandHandler_HasARowHere()
    {
        // A new instructor command must be added to one of the tables above, or this fails.
        var covered = ContentCommands.Keys.Concat(QuestionCommands.Keys).ToHashSet();
        var expected = new Dictionary<string, Type>
        {
            ["CreateSection"] = typeof(CreateCourseSectionCommandHandler),
            ["UpdateSection"] = typeof(UpdateCourseSectionCommandHandler),
            ["DeleteSection"] = typeof(DeleteCourseSectionCommandHandler),
            ["CreateLecture"] = typeof(CreateCourseLectureCommandHandler),
            ["UpdateLecture"] = typeof(UpdateCourseLectureCommandHandler),
            ["MoveLesson"] = typeof(MoveLessonCommandHandler),
            ["MoveSection"] = typeof(MoveSectionCommandHandler),
            ["DeleteLecture"] = typeof(DeleteCourseLectureCommandHandler),
            ["AddQuizQuestion"] = typeof(AddQuizQuestionToSectionCommandHandler),
            ["DeleteQuizQuestion"] = typeof(DeleteQuizQuestionCommandHandler),
            ["UpdateQuizQuestion"] = typeof(UpdateQuizQuestionCommandHandler),
            ["UpdateQuizSettings"] = typeof(UpdateQuizSettingsCommandHandler),
            ["CreateAttachment"] = typeof(CreateLectureAttachmentCommandHandler),
            ["DeleteAttachment"] = typeof(DeleteLectureAttachmentCommandHandler),
            ["ModerateQuestion"] = typeof(ModerateLectureQuestionCommandHandler),
            ["ReplyToQuestion"] = typeof(ReplyLectureQuestionCommandHandler),
            ["ReportQuestion"] = typeof(ReportLectureQuestionCommandHandler),
        };
        Assert.Equal(expected.Keys.Order(), covered.Order());

        var curriculumHandlers = typeof(CreateCourseSectionCommandHandler).Assembly.GetTypes()
            .Where(t => t.Namespace is "Madarik.Application.Features.Courses.Commands.Curriculum" && t.Name.EndsWith("CommandHandler", StringComparison.Ordinal))
            .ToHashSet();
        Assert.True(curriculumHandlers.Count >= 9, "the curriculum namespace moved; update this test");
        Assert.Empty(curriculumHandlers.Except(expected.Values));
    }
}
