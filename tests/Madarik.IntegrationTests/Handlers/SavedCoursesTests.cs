using Madarik.Application.Common.Exceptions;
using Madarik.Application.Features.SavedCourses;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>a student saves published courses for later; the list is theirs alone.</summary>
public sealed class SavedCoursesTests
{
    private const string Sara = "sara";
    private const string Omar = "omar";

    private sealed record Seeded(AppDbContext Db, Course First, Course Second, Course Draft, string DatabaseName);

    private static async Task<Seeded> SeedAsync()
    {
        var databaseName = $"Saved_{Guid.NewGuid():N}";
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(databaseName).Options);
        var category = new Category("Eng", "هندسة", "eng");
        var instructor = new InstructorProfile("Lina", "لينا", "T", "ل", "B", "ن", "B", "ن", null, "instructor");
        Course New(string slug, CourseStatus status) => new(slug, "دورة " + slug, slug, "Valid description.", "وصف صالح للدورة.",
            20m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, status: status);
        var first = New("first", CourseStatus.Published);
        var second = New("second", CourseStatus.Published);
        var draft = New("draft", CourseStatus.Draft);
        db.AddRange(category, instructor, first, second, draft);
        await db.SaveChangesAsync();
        return new Seeded(db, first, second, draft, databaseName);
    }

    private static SaveCourseCommandHandler Save(AppDbContext db, string user) => new(db, TestUser.Student(user));

    [Fact]
    public async Task AC11_1_SavingTwice_KeepsOneRow()
    {
        var s = await SeedAsync();

        Assert.Equal(SaveCourseOutcome.Saved, await Save(s.Db, Sara).Handle(new SaveCourseCommand(s.First.Id), default));
        Assert.Equal(SaveCourseOutcome.AlreadySaved, await Save(s.Db, Sara).Handle(new SaveCourseCommand(s.First.Id), default));

        Assert.Equal(1, await s.Db.SavedCourses.CountAsync());
    }

    [Fact]
    public async Task AC11_1_AnUnpublishedCourse_CannotBeSaved()
    {
        var s = await SeedAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => Save(s.Db, Sara).Handle(new SaveCourseCommand(s.Draft.Id), default).AsTask());
    }

    [Fact]
    public async Task AC11_3_TheList_IsNewestFirst_AndHidesAnUnpublishedCourseWithoutDeletingIt()
    {
        var s = await SeedAsync();
        await Save(s.Db, Sara).Handle(new SaveCourseCommand(s.First.Id), default);
        await Save(s.Db, Sara).Handle(new SaveCourseCommand(s.Second.Id), default);
        // The in-memory clock gives both the same time: the newer id (UUID v7) breaks the tie.
        var list = await new GetMySavedCoursesQueryHandler(s.Db, TestUser.Student(Sara)).Handle(new GetMySavedCoursesQuery(), default);
        Assert.Equal(["second", "first"], list.Items.Select(i => i.Slug));

        s.First.ChangeStatusByAdmin(CourseStatus.Archived);
        await s.Db.SaveChangesAsync();

        var after = await new GetMySavedCoursesQueryHandler(s.Db, TestUser.Student(Sara)).Handle(new GetMySavedCoursesQuery(), default);
        Assert.Equal(["second"], after.Items.Select(i => i.Slug));
        Assert.Equal(2, await s.Db.SavedCourses.CountAsync());   // kept silently in case it returns
    }

    [Fact]
    public async Task AC11_4_AnEnrolledCourse_LeavesTheList_AndCannotBeSavedAgain()
    {
        var s = await SeedAsync();
        await Save(s.Db, Sara).Handle(new SaveCourseCommand(s.First.Id), default);
        s.Db.Enrollments.Add(new Enrollment(Sara, s.First.Id));
        await s.Db.SaveChangesAsync();

        var marks = await new GetMySavedCourseIdsQueryHandler(s.Db, TestUser.Student(Sara)).Handle(new GetMySavedCourseIdsQuery(), default);
        Assert.Empty(marks.Saved);
        Assert.Equal([s.First.Id], marks.Enrolled);
        var omars = await new GetMySavedCourseIdsQueryHandler(s.Db, TestUser.Student(Omar)).Handle(new GetMySavedCourseIdsQuery(), default);
        Assert.Empty(omars.Enrolled);
        Assert.Equal(SaveCourseOutcome.AlreadyEnrolled, await Save(s.Db, Sara).Handle(new SaveCourseCommand(s.First.Id), default));
    }

    [Fact]
    public async Task AC11_5_RemovingAnotherStudentsSavedCourse_IsNotFound_AndNothingChanges()
    {
        var s = await SeedAsync();
        await Save(s.Db, Sara).Handle(new SaveCourseCommand(s.First.Id), default);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            new RemoveSavedCourseCommandHandler(s.Db, TestUser.Student(Omar)).Handle(new RemoveSavedCourseCommand(s.First.Id), default).AsTask());

        Assert.Equal(1, await s.Db.SavedCourses.CountAsync(x => x.StudentUserId == Sara));
        var omarsList = await new GetMySavedCoursesQueryHandler(s.Db, TestUser.Student(Omar)).Handle(new GetMySavedCoursesQuery(), default);
        Assert.Empty(omarsList.Items);
    }

    [Fact]
    public async Task AC11_1_Removing_DeletesTheRowForReal_SoTheCourseCanBeSavedAgain()
    {
        var s = await SeedAsync();
        await Save(s.Db, Sara).Handle(new SaveCourseCommand(s.First.Id), default);

        Assert.True(await new RemoveSavedCourseCommandHandler(s.Db, TestUser.Student(Sara)).Handle(new RemoveSavedCourseCommand(s.First.Id), default));
        Assert.Empty(await s.Db.SavedCourses.IgnoreQueryFilters().ToListAsync());
        Assert.Equal(SaveCourseOutcome.Saved, await Save(s.Db, Sara).Handle(new SaveCourseCommand(s.First.Id), default));
    }

    /// <summary>Fails every save, the way a lost connection or a broken constraint other than the unique index would.</summary>
    private sealed class FailingSaves : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default)
            => throw new DbUpdateException("the database refused the save");
    }

    [Fact]
    public async Task AFailedSave_ThatLeftNoRow_IsNotReportedAsSaved()
    {
        var s = await SeedAsync();
        await using var failing = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(s.DatabaseName)
            .AddInterceptors(new FailingSaves()).Options);

        await Assert.ThrowsAsync<DbUpdateException>(() => Save(failing, Sara).Handle(new SaveCourseCommand(s.First.Id), default).AsTask());
        Assert.Empty(await s.Db.SavedCourses.ToListAsync());
    }

    [Fact]
    public async Task TheList_HoldsAtMost100Courses()
    {
        var s = await SeedAsync();
        for (var i = 0; i < SavedCourse.MaxPerStudent; i++)
            s.Db.SavedCourses.Add(new SavedCourse(Sara, Guid.NewGuid()));
        await s.Db.SaveChangesAsync();

        Assert.Equal(SaveCourseOutcome.ListFull, await Save(s.Db, Sara).Handle(new SaveCourseCommand(s.First.Id), default));
    }
}
