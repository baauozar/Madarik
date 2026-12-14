// Two concurrent edits of the same item: the form returns the RowVersion it read, and saving an old version is rejected instead of wiping the newer edit.
using Madarik.Application.Common.Options;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Application.Features.Courses.Commands.Admin;
using Madarik.Application.Features.Courses.Commands.ChangeStatus;
using Madarik.Application.Features.Courses.Commands.Curriculum;
using Madarik.Application.Features.Courses.Commands.UpdateCourse;
using Madarik.Application.Features.Instructors.Announcements;
using Madarik.Application.Features.Instructors.Commands.UpdateInstructor;
using Madarik.Application.Features.Instructors.Profile;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

public sealed class ConcurrentEditTests
{
    private static AppDbContext NewDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase($"Madarik_Concurrency_{Guid.NewGuid():N}").Options);

    private static readonly byte[] Opened = [1, 1, 1, 1, 1, 1, 1, 1];
    private static readonly byte[] SavedSinceBySomeoneElse = [2, 2, 2, 2, 2, 2, 2, 2];

    /// <summary>Every edit form shared by more than one person carries the version it was opened with.</summary>
    [Theory]
    [InlineData(typeof(UpdateCourseCommand))]
    [InlineData(typeof(UpdateBlogPostCommand))]
    [InlineData(typeof(UpdateCategoryCommand))]
    [InlineData(typeof(UpdateInstructorCommand))]
    [InlineData(typeof(SaveMyInstructorProfileCommand))]
    [InlineData(typeof(UpdateTestimonialCommand))]
    [InlineData(typeof(UpdateCourseSectionCommand))]
    [InlineData(typeof(UpdateCourseLectureCommand))]
    [InlineData(typeof(UpdateQuizQuestionCommand))]
    [InlineData(typeof(UpdateQuizSettingsCommand))]
    [InlineData(typeof(UpdateCourseAnnouncementCommand))]
    [InlineData(typeof(ChangeCourseStatusCommand))]
    [InlineData(typeof(UpdateCouponCommand))]
    public void SharedEditCommands_CarryTheRowVersion(Type command)
        => Assert.Equal(typeof(byte[]), command.GetProperty("RowVersion")?.PropertyType);

    [Fact]
    public async Task Category_StaleForm_IsRejected_FreshFormSaves()
    {
        var db = NewDb();
        var category = new Category("Eng", "هندسة", "eng") { RowVersion = SavedSinceBySomeoneElse };
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        var handler = new UpdateCategoryCommandHandler(db);

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(async () =>
            await handler.Handle(new UpdateCategoryCommand(category.Id, "Stale", "قديم", "eng", Opened), default));
        Assert.Equal("Eng", (await db.Categories.SingleAsync()).NameEn);

        Assert.True(await handler.Handle(new UpdateCategoryCommand(category.Id, "Fresh", "جديد", "eng", SavedSinceBySomeoneElse), default));
        Assert.Equal("Fresh", (await db.Categories.SingleAsync()).NameEn);
    }

    [Fact]
    public async Task Testimonial_StaleForm_IsRejected()
    {
        var db = NewDb();
        var item = new Testimonial("Sara", "سارة", "Great", "رائع", "/a.jpg") { RowVersion = SavedSinceBySomeoneElse };
        db.Testimonials.Add(item);
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(async () =>
            await new UpdateTestimonialCommandHandler(db).Handle(
                new UpdateTestimonialCommand(item.Id, "X", "س", "Q", "ق", "/a.jpg", 1, Opened), default));
        Assert.Equal("Great", (await db.Testimonials.SingleAsync()).QuoteEn);
    }

    [Fact]
    public async Task Instructor_AdminEditWithAStaleForm_IsRejected()
    {
        var db = NewDb();
        var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", "inst") { EditVersion = Guid.CreateVersion7() };
        db.InstructorProfiles.Add(instructor);
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(async () =>
            await new UpdateInstructorCommandHandler(db).Handle(
                new UpdateInstructorCommand(instructor.Id, "X", "س", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", Guid.CreateVersion7().ToByteArray()), default));
        Assert.Equal("A", (await db.InstructorProfiles.SingleAsync()).FullNameEn);
    }

    private static async Task<(AppDbContext Db, Course Course)> CourseInReviewAsync()
    {
        var (db, course, _, _) = await CourseInReviewWithCurriculumAsync();
        return (db, course);
    }

    private static async Task<(AppDbContext Db, Course Course, CourseSection Second, CourseLecture Lesson)> CourseInReviewWithCurriculumAsync()
    {
        var db = NewDb();
        var category = new Category("Eng", "هندسة", "eng");
        var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", "inst");
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.PendingReview)
        { EditVersion = Guid.CreateVersion7() };
        var section = new CourseSection(course.Id, "S1", "ق1", 1);
        var second = new CourseSection(course.Id, "S2", "ق2", 2);
        var lesson = new CourseLecture(section.Id, "L1", "د1", "05:00", 1);
        db.AddRange(category, instructor, course, section, second, lesson, new CourseLecture(second.Id, "L2", "د2", "05:00", 1));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return (db, course, second, lesson);
    }

    private static ChangeCourseStatusCommandHandler StatusHandler(AppDbContext db) => new(
        db, TestUser.Admin(), new RecordingAudit(), new CountingNotifications(), BlankUserDirectory.Instance,
        Options.Create(new AppOptions { PublicBaseUrl = "https://madarik.test" }));

    /// <summary>The admin decides on the version they reviewed: if the instructor changed the course after the page loaded, it is refused.</summary>
    [Fact]
    public async Task CourseDecision_OnAVersionTheInstructorChangedSince_IsRejected_TheReviewedVersionPublishes()
    {
        var (db, course) = await CourseInReviewAsync();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(async () => await StatusHandler(db).Handle(
            new ChangeCourseStatusCommand(course.Id, CourseStatus.Published, null, Guid.CreateVersion7().ToByteArray()), default));
        Assert.Equal(CourseStatus.PendingReview, (await db.Courses.SingleAsync()).Status);

        db.ChangeTracker.Clear();
        Assert.True(await StatusHandler(db).Handle(
            new ChangeCourseStatusCommand(course.Id, CourseStatus.Published, null, course.EditVersion.ToByteArray()), default));
        Assert.Equal(CourseStatus.Published, (await db.Courses.SingleAsync()).Status);
    }

    /// <summary>
    /// The admin opened the review page, then the instructor changed the curriculum of the course in review: those edits touch
    /// other rows, so they renew the course's EditVersion themselves, and Publish from the old page is refused.
    /// </summary>
    [Theory]
    [InlineData("add lesson")]
    [InlineData("add section")]
    [InlineData("add quiz question")]
    [InlineData("add attachment")]
    [InlineData("move section")]
    [InlineData("move lesson")]
    public async Task CourseDecision_AfterTheInstructorChangedTheCurriculum_IsRejected(string edit)
    {
        var (db, course, second, lesson) = await CourseInReviewWithCurriculumAsync();
        var reviewed = course.EditVersion.ToByteArray();
        var owner = TestUser.Instructor("inst");

        switch (edit)
        {
            case "add lesson":
                await new CreateCourseLectureCommandHandler(db, owner, TestCompletion.For(db))
                    .Handle(new CreateCourseLectureCommand(second.Id, "L3", "د3", "05:00", false, 2), default);
                break;
            case "add section":
                await new CreateCourseSectionCommandHandler(db, owner).Handle(new CreateCourseSectionCommand(course.Id, "S3", "ق3", 3), default);
                break;
            case "add quiz question":
                await new AddQuizQuestionToSectionCommandHandler(db, owner).Handle(
                    new AddQuizQuestionToSectionCommand(second.Id, "Quiz", "اختبار", "Q?", "س؟", "a", "b", "c", "d", 0), default);
                break;
            case "add attachment":
                await new CreateLectureAttachmentCommandHandler(db, owner, new ClassroomAccessService(db, owner))
                    .Handle(new CreateLectureAttachmentCommand(lesson.Id, "Slides", "الشرائح", "/uploads/slides.pdf"), default);
                break;
            case "move section":
                await new MoveSectionCommandHandler(db, owner).Handle(new MoveSectionCommand(second.Id, MoveDirection.Up, null), default);
                break;
            case "move lesson":
                await new CreateCourseLectureCommandHandler(db, owner, TestCompletion.For(db))
                    .Handle(new CreateCourseLectureCommand(second.Id, "L3", "د3", "05:00", false, 2), default);
                db.ChangeTracker.Clear();
                reviewed = (await db.Courses.SingleAsync()).EditVersion.ToByteArray(); // the page was opened after the lesson was added
                var added = await db.CourseLectures.SingleAsync(l => l.TitleEn == "L3");
                await new MoveLessonCommandHandler(db, owner).Handle(new MoveLessonCommand(added.Id, MoveDirection.Up, null), default);
                break;
        }
        db.ChangeTracker.Clear();
        Assert.Equal(CourseStatus.PendingReview, (await db.Courses.SingleAsync()).Status);

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(async () => await StatusHandler(db).Handle(
            new ChangeCourseStatusCommand(course.Id, CourseStatus.Published, null, reviewed), default));
        Assert.Equal(CourseStatus.PendingReview, (await db.Courses.SingleAsync()).Status);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(new byte[0])]
    public async Task CourseDecision_WithoutAVersion_IsRejected(byte[]? posted)
    {
        var (db, course) = await CourseInReviewAsync();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(async () => await StatusHandler(db).Handle(
            new ChangeCourseStatusCommand(course.Id, CourseStatus.Draft, "The second lesson has no sound.", posted), default));
        Assert.Equal(CourseStatus.PendingReview, (await db.Courses.SingleAsync()).Status);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(new byte[0])]
    public async Task FormWithoutAVersion_IsRejected_WhenTheRowHasOne(byte[]? posted)
    {
        var db = NewDb();
        var category = new Category("Eng", "هندسة", "eng") { RowVersion = SavedSinceBySomeoneElse };
        db.Categories.Add(category);
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(async () =>
            await new UpdateCategoryCommandHandler(db).Handle(new UpdateCategoryCommand(category.Id, "Lost", "ضائع", "eng", posted), default));
        Assert.Equal("Eng", (await db.Categories.SingleAsync()).NameEn);
    }

    [Fact]
    public async Task RowWithoutAVersion_InMemoryOnly_StillSaves()
    {
        var db = NewDb();
        var category = new Category("Eng", "هندسة", "eng");
        db.Categories.Add(category);
        await db.SaveChangesAsync();

        Assert.True(await new UpdateCategoryCommandHandler(db).Handle(new UpdateCategoryCommand(category.Id, "New", "جديد", "eng", RowVersion: null), default));
    }
}
