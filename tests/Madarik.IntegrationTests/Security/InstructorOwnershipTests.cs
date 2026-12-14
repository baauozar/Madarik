using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Classroom.Queries;
using Madarik.Application.Features.Courses.Commands.Curriculum;
using Madarik.Application.Features.Courses.Commands.DeleteCourse;
using Madarik.Application.Features.Courses.Commands.UpdateCourse;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Security;

public sealed class InstructorOwnershipTests
{
    private static TestUser FakeCurrentUser(string userId, bool isAdmin = false)
        => new(userId, isAdmin ? AppRoles.Admin : AppRoles.Instructor) { Email = $"{userId}@test.local" };

    private sealed class ThrowingFileStorage : ISecureFileStorageService
    {
        public Task<string> SaveSecureImageAsync(System.IO.Stream fileStream, string originalFileName, long fileSize, string subFolder, CancellationToken ct = default)
            => throw new InvalidOperationException("No file may be written in this test.");

        public Task DeleteUploadedImageAsync(string? url, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class RecordingFileStorage : ISecureFileStorageService
    {
        public int Calls { get; private set; }
        public Task<string> SaveSecureImageAsync(System.IO.Stream fileStream, string originalFileName, long fileSize, string subFolder, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult($"/uploads/{subFolder}/new-cover.webp");
        }

        public List<string?> Deleted { get; } = [];
        public Task DeleteUploadedImageAsync(string? url, CancellationToken ct = default)
        {
            Deleted.Add(url);
            return Task.CompletedTask;
        }
    }

    private static AppDbContext CreateIsolatedDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"Madarik_IdorTests_{Guid.NewGuid():N}")
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public async Task InstructorA_CannotModify_InstructorB_Course_Section_Or_Lecture()
    {
        await using var db = CreateIsolatedDbContext();

        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructorA = new InstructorProfile("Instructor A", "مدرب أ", "Title", "لقب", "Bio", "نبذة", "Bio", "نبذة", "/a.jpg", "user-a-id");
        var instructorB = new InstructorProfile("Instructor B", "مدرب ب", "Title", "لقب", "Bio", "نبذة", "Bio", "نبذة", "/b.jpg", "user-b-id");

        await db.Categories.AddAsync(category);
        await db.InstructorProfiles.AddRangeAsync(instructorA, instructorB);

        var courseB = new Course(
            "Course B Title", "عنوان كورس ب", "course-b-slug",
            "Valid description for course B.", "وصف صالح لكورس المدرب ب.",
            49m, "/thumb.jpg", "https://player.vimeo.com/video/67957799",
            category.Id, instructorB.Id, true, 0, 120, CourseStatus.Published);

        await db.Courses.AddAsync(courseB);

        var sectionB = new CourseSection(courseB.Id, "Section B", "قسم ب", 1);
        await db.CourseSections.AddAsync(sectionB);

        var lectureB = new CourseLecture(sectionB.Id, "Lecture B", "درس ب", "05:00", 1, false);
        await db.CourseLectures.AddAsync(lectureB);
        await db.SaveChangesAsync();

        var currentUserA = FakeCurrentUser("user-a-id", isAdmin: false);

        // 1. Instructor A attempts to update Instructor B's course -> NotFoundException
        var updateHandler = new UpdateCourseCommandHandler(db, currentUserA, new ThrowingFileStorage());
        await Assert.ThrowsAsync<NotFoundException>(() =>
            updateHandler.Handle(new UpdateCourseCommand(
                courseB.Id, "Hacked", "مخترق", "hacked", "Desc", "وصف",
                10m, "/t.jpg", "https://player.vimeo.com/video/67957799",
                category.Id, RowVersion: null, InstructorProfileId: instructorA.Id, IsPopular: true), CancellationToken.None).AsTask());

        // 2. Instructor A attempts to add a section to Instructor B's course -> NotFoundException
        var addSectionHandler = new CreateCourseSectionCommandHandler(db, currentUserA);
        await Assert.ThrowsAsync<NotFoundException>(() =>
            addSectionHandler.Handle(new CreateCourseSectionCommand(courseB.Id, "Injected", "محقون", 2), CancellationToken.None).AsTask());

        // 3. Instructor A attempts to delete Instructor B's section -> NotFoundException
        var deleteSectionHandler = new DeleteCourseSectionCommandHandler(db, currentUserA, TestCompletion.For(db));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            deleteSectionHandler.Handle(new DeleteCourseSectionCommand(sectionB.Id), CancellationToken.None).AsTask());

        // 4. Instructor A attempts to add a lecture to Instructor B's section -> NotFoundException
        var addLectureHandler = new CreateCourseLectureCommandHandler(db, currentUserA, TestCompletion.For(db));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            addLectureHandler.Handle(new CreateCourseLectureCommand(sectionB.Id, "Injected", "محقون", "05:00", false, 2), CancellationToken.None).AsTask());

        // 5. Instructor A attempts to delete Instructor B's lecture -> NotFoundException
        var deleteLectureHandler = new DeleteCourseLectureCommandHandler(db, currentUserA, TestCompletion.For(db));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            deleteLectureHandler.Handle(new DeleteCourseLectureCommand(lectureB.Id), CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task AdminEdit_WithoutInstructorOrFeatured_KeepsBoth()
    {
        await using var db = CreateIsolatedDbContext();

        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("B", "ب", "T", "ل", "B", "ن", "B", "ن", "/b.jpg", "user-b-id");
        await db.AddRangeAsync(category, instructor);
        var course = new Course(
            "Course Title", "عنوان الدورة", "course-slug",
            "Valid description for the course.", "وصف صالح للدورة هنا.",
            49m, "/thumb.jpg", "https://player.vimeo.com/video/67957799",
            category.Id, instructor.Id, true, 0, 120, CourseStatus.Published);
        await db.Courses.AddAsync(course);
        await db.SaveChangesAsync();

        // the edit form (which the admin also opens) does not send the instructor or "featured".
        await new UpdateCourseCommandHandler(db, FakeCurrentUser("admin-id", isAdmin: true), new ThrowingFileStorage()).Handle(new UpdateCourseCommand(
            course.Id, "Renamed Title", "عنوان جديد", "course-slug", "Valid description for the course.", "وصف صالح للدورة هنا.",
            59m, "/thumb.jpg", "https://player.vimeo.com/video/67957799", category.Id, RowVersion: null), CancellationToken.None);

        var saved = await db.Courses.AsNoTracking().SingleAsync(c => c.Id == course.Id);
        Assert.Equal(instructor.Id, saved.InstructorProfileId);
        Assert.True(saved.IsPopular);
        Assert.Equal("Renamed Title", saved.TitleEn);
        Assert.Equal(CourseStatus.Published, saved.Status); // the admin's edit is not sent back to review
    }

    [Fact]
    public async Task Instructor_CannotDeleteAPublishedCourse_AdminCan()
    {
        await using var db = CreateIsolatedDbContext();
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("B", "ب", "T", "ل", "B", "ن", "B", "ن", "/b.jpg", "user-b-id");
        await db.AddRangeAsync(category, instructor);
        var course = new Course(
            "Course Title", "عنوان الدورة", "course-slug",
            "Valid description for the course.", "وصف صالح للدورة هنا.",
            49m, "/thumb.jpg", "https://player.vimeo.com/video/67957799",
            category.Id, instructor.Id, false, 0, 120, CourseStatus.Published);
        await db.Courses.AddAsync(course);
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<Madarik.Domain.Exceptions.BusinessRuleException>(() =>
            new DeleteCourseCommandHandler(db, FakeCurrentUser("user-b-id")).Handle(new DeleteCourseCommand(course.Id), CancellationToken.None).AsTask());
        Assert.False((await db.Courses.SingleAsync()).IsDeleted);

        Assert.True(await new DeleteCourseCommandHandler(db, FakeCurrentUser("admin-id", isAdmin: true)).Handle(new DeleteCourseCommand(course.Id), CancellationToken.None));
    }

    [Fact]
    public async Task EditForm_OpenedBeforeAnotherSave_IsRejected_InsteadOfOverwritingIt()
    {
        await using var db = CreateIsolatedDbContext();

        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("B", "ب", "T", "ل", "B", "ن", "B", "ن", "/b.jpg", "user-b-id");
        await db.AddRangeAsync(category, instructor);
        var course = new Course(
            "Course Title", "عنوان الدورة", "course-slug",
            "Valid description for the course.", "وصف صالح للدورة هنا.",
            49m, "/thumb.jpg", "https://player.vimeo.com/video/67957799",
            category.Id, instructor.Id, false, 0, 120, CourseStatus.Draft);
        var current = Guid.CreateVersion7();
        course.EditVersion = current; // InMemory has no interceptor here: the content version after someone else's save
        await db.Courses.AddAsync(course);
        await db.SaveChangesAsync();

        UpdateCourseCommand Edit(string title, byte[] formVersion) => new(
            course.Id, title, "عنوان الدورة", "course-slug", "Valid description for the course.", "وصف صالح للدورة هنا.",
            49m, "/thumb.jpg", "https://player.vimeo.com/video/67957799", category.Id, RowVersion: formVersion);
        var handler = new UpdateCourseCommandHandler(db, FakeCurrentUser("admin-id", isAdmin: true), new ThrowingFileStorage());

        await Assert.ThrowsAsync<Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException>(() =>
            handler.Handle(Edit("Stale Title", Guid.CreateVersion7().ToByteArray()), CancellationToken.None).AsTask());

        db.ChangeTracker.Clear();
        Assert.Equal("Course Title", (await db.Courses.SingleAsync()).TitleEn);

        // A form opened on the current version saves normally.
        await handler.Handle(Edit("Fresh Title", current.ToByteArray()), CancellationToken.None);
        db.ChangeTracker.Clear();
        Assert.Equal("Fresh Title", (await db.Courses.SingleAsync()).TitleEn);
    }

    [Fact]
    public async Task CoverUpload_OnEdit_IsWrittenOnlyForTheOwner_AndSendsThePublishedCourseBackToReview()
    {
        await using var db = CreateIsolatedDbContext();

        var category = new Category("Engineering", "الهندسة", "engineering");
        var owner = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", "user-a-id");
        await db.AddRangeAsync(category, owner);
        var course = new Course(
            "Course Title", "عنوان الدورة", "course-slug",
            "Valid description for the course.", "وصف صالح للدورة هنا.",
            49m, "/thumb.jpg", "https://player.vimeo.com/video/67957799",
            category.Id, owner.Id, false, 0, 120, CourseStatus.Published);
        await db.Courses.AddAsync(course);
        await db.SaveChangesAsync();

        UpdateCourseCommand Command(System.IO.Stream content) => new(
            course.Id, "Course Title", "عنوان الدورة", "course-slug", "Valid description for the course.", "وصف صالح للدورة هنا.",
            49m, "/thumb.jpg", "https://player.vimeo.com/video/67957799", category.Id, RowVersion: null,
            ThumbnailUpload: new Madarik.Application.Common.Models.FileUpload(content, "cover.png", content.Length, "image/png"));

        // another instructor: NotFound before any write to disk.
        var otherStorage = new RecordingFileStorage();
        await using (var content = new System.IO.MemoryStream([1, 2, 3]))
        {
            await Assert.ThrowsAsync<NotFoundException>(() => new UpdateCourseCommandHandler(db, FakeCurrentUser("user-b-id"), otherStorage)
                .Handle(Command(content), CancellationToken.None).AsTask());
        }
        Assert.Equal(0, otherStorage.Calls);

        var ownerStorage = new RecordingFileStorage();
        await using (var content = new System.IO.MemoryStream([1, 2, 3]))
        {
            await new UpdateCourseCommandHandler(db, FakeCurrentUser("user-a-id"), ownerStorage)
                .Handle(Command(content), CancellationToken.None);
        }

        var saved = await db.Courses.AsNoTracking().SingleAsync(c => c.Id == course.Id);
        Assert.Equal(1, ownerStorage.Calls);
        Assert.Equal("/uploads/courses/new-cover.webp", saved.ThumbnailUrl);
        Assert.Equal(CourseStatus.PendingReview, saved.Status);
        Assert.Equal(["/thumb.jpg"], ownerStorage.Deleted); // the replaced cover is cleaned up (the store ignores non-upload paths)
    }

    [Fact]
    public async Task Instructor_CannotPointTheCoverAtAnotherCoursesUpload_NorDeleteAFileAnotherCourseStillUses()
    {
        await using var db = CreateIsolatedDbContext();

        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructorA = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", "user-a-id");
        var instructorB = new InstructorProfile("B", "ب", "T", "ل", "B", "ن", "B", "ن", "/b.jpg", "user-b-id");
        await db.AddRangeAsync(category, instructorA, instructorB);
        const string coverOfB = "/uploads/courses/0123456789abcdef0123456789abcdef.webp";
        Course NewCourse(string slug, string thumb, Guid instructorId) => new(
            "Course Title", "عنوان الدورة", slug,
            "Valid description for the course.", "وصف صالح للدورة هنا.",
            49m, thumb, "https://player.vimeo.com/video/67957799",
            category.Id, instructorId, false, 0, 120, CourseStatus.Draft);
        var courseA = NewCourse("course-a", "/thumb.jpg", instructorA.Id);
        var courseB = NewCourse("course-b", coverOfB, instructorB.Id);
        await db.Courses.AddRangeAsync(courseA, courseB);
        await db.SaveChangesAsync();

        UpdateCourseCommand Edit(string thumbnailUrl, Madarik.Application.Common.Models.FileUpload? upload = null) => new(
            courseA.Id, "Course Title", "عنوان الدورة", "course-a", "Valid description for the course.", "وصف صالح للدورة هنا.",
            49m, thumbnailUrl, "https://player.vimeo.com/video/67957799", category.Id, RowVersion: null, ThumbnailUpload: upload);

        // 1. A typed path to B's uploaded cover is refused, and nothing is saved.
        var storage = new RecordingFileStorage();
        var handler = new UpdateCourseCommandHandler(db, FakeCurrentUser("user-a-id"), storage);
        await Assert.ThrowsAsync<Madarik.Domain.Exceptions.BusinessRuleException>(() =>
            handler.Handle(Edit(coverOfB), CancellationToken.None).AsTask());
        db.ChangeTracker.Clear();
        Assert.Equal("/thumb.jpg", (await db.Courses.AsNoTracking().SingleAsync(c => c.Id == courseA.Id)).ThumbnailUrl);

        // 2. Legacy data where both courses share the file: replacing A's cover must not delete B's.
        var legacy = await db.Courses.SingleAsync(c => c.Id == courseA.Id);
        db.Entry(legacy).Property(c => c.ThumbnailUrl).CurrentValue = coverOfB;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        await using (var content = new System.IO.MemoryStream([1, 2, 3]))
        {
            await handler.Handle(
                Edit(coverOfB, new Madarik.Application.Common.Models.FileUpload(content, "cover.png", content.Length, "image/png")),
                CancellationToken.None);
        }
        Assert.Empty(storage.Deleted);
        Assert.Equal(coverOfB, (await db.Courses.AsNoTracking().SingleAsync(c => c.Id == courseB.Id)).ThumbnailUrl);
    }

    [Fact]
    public async Task InstructorA_CannotRead_InstructorB_CourseAnalytics_ButOwnerAndAdminCan()
    {
        await using var db = CreateIsolatedDbContext();

        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructorA = new InstructorProfile("Instructor A", "مدرب أ", "Title", "لقب", "Bio", "نبذة", "Bio", "نبذة", "/a.jpg", "user-a-id");
        var instructorB = new InstructorProfile("Instructor B", "مدرب ب", "Title", "لقب", "Bio", "نبذة", "Bio", "نبذة", "/b.jpg", "user-b-id");
        await db.Categories.AddAsync(category);
        await db.InstructorProfiles.AddRangeAsync(instructorA, instructorB);

        var courseB = new Course(
            "Course B Title", "عنوان كورس ب", "course-b-slug",
            "Valid description for course B.", "وصف صالح لكورس المدرب ب.",
            49m, "/thumb.jpg", "https://player.vimeo.com/video/67957799",
            category.Id, instructorB.Id, true, 0, 120, CourseStatus.Draft);
        await db.Courses.AddAsync(courseB);
        await db.SaveChangesAsync();

        GetCourseDropOffAnalyticsQueryHandler HandlerFor(TestUser user)
            => new(db, new ClassroomAccessService(db, user), user);

        var query = new GetCourseDropOffAnalyticsQuery(courseB.Id);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            HandlerFor(FakeCurrentUser("user-a-id")).Handle(query, CancellationToken.None).AsTask());

        Assert.NotNull(await HandlerFor(FakeCurrentUser("user-b-id")).Handle(query, CancellationToken.None));
        Assert.NotNull(await HandlerFor(FakeCurrentUser("admin-id", isAdmin: true)).Handle(query, CancellationToken.None));
    }

    private static async Task<(AppDbContext Db, Course Course, Guid CategoryId)> SeedPublishedPopularCourseAsync()
    {
        var db = CreateIsolatedDbContext();
        var category = new Category("Engineering", "الهندسة", "engineering");
        var owner = new InstructorProfile("Owner", "المالك", "Title", "لقب", "Bio", "نبذة", "Bio", "نبذة", "/o.jpg", "owner-id");
        await db.Categories.AddAsync(category);
        await db.InstructorProfiles.AddAsync(owner);
        var course = new Course(
            "Live Course", "دورة منشورة", "live-course",
            "Valid description for the live course.", "وصف صالح للدورة المنشور.",
            49m, "/thumb.jpg", "https://player.vimeo.com/video/67957799",
            category.Id, owner.Id, true, 0, 120, CourseStatus.Published);
        await db.Courses.AddAsync(course);
        await db.SaveChangesAsync();
        return (db, course, category.Id);
    }

    private static UpdateCourseCommand EditOf(Course c, Guid categoryId, bool isPopular) => new(
        c.Id, "Live Course v2", "دورة منشورة 2", "live-course", "Valid description for the live course.", "وصف صالح للدورة المنشور.",
        59m, "/thumb.jpg", "https://player.vimeo.com/video/67957799", categoryId, RowVersion: null, IsPopular: isPopular);

    [Fact]
    public async Task OwnerEdit_OfPublishedCourse_GoesBackToReview_AndCannotChangeIsPopular()
    {
        var (db, course, categoryId) = await SeedPublishedPopularCourseAsync();
        await using var _ = db;

        await new UpdateCourseCommandHandler(db, FakeCurrentUser("owner-id"), new ThrowingFileStorage())
            .Handle(EditOf(course, categoryId, isPopular: false), CancellationToken.None);

        var saved = await db.Courses.AsNoTracking().SingleAsync();
        Assert.Equal(CourseStatus.PendingReview, saved.Status);
        Assert.True(saved.IsPopular); // the admin's choice survives the instructor's save
    }

    [Fact]
    public async Task AdminEdit_OfPublishedCourse_StaysPublished()
    {
        var (db, course, categoryId) = await SeedPublishedPopularCourseAsync();
        await using var _ = db;

        await new UpdateCourseCommandHandler(db, FakeCurrentUser("admin-id", isAdmin: true), new ThrowingFileStorage())
            .Handle(EditOf(course, categoryId, isPopular: false), CancellationToken.None);

        var saved = await db.Courses.AsNoTracking().SingleAsync();
        Assert.Equal(CourseStatus.Published, saved.Status);
        Assert.False(saved.IsPopular);
    }

    [Fact]
    public async Task OwnerAddingSection_ToPublishedCourse_SendsItBackToReview()
    {
        var (db, course, _) = await SeedPublishedPopularCourseAsync();
        await using var __ = db;

        await new CreateCourseSectionCommandHandler(db, FakeCurrentUser("owner-id"))
            .Handle(new CreateCourseSectionCommand(course.Id, "New section", "قسم جديد", 1), CancellationToken.None);

        Assert.Equal(CourseStatus.PendingReview, (await db.Courses.AsNoTracking().SingleAsync()).Status);
    }
}
