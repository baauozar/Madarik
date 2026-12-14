using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Checkout;
using Madarik.Application.Features.Courses.Commands.UpdateCourse;
using Madarik.Application.Features.Courses.Queries.GetCourseForAdminEdit;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.Infrastructure;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>Admin "Edit details": the admin form reuses <see cref="UpdateCourseCommand"/> and sends no instructor, link or "Popular".</summary>
public sealed class AdminEditsCourseDetailsTests
{
    private const string Video = "https://player.vimeo.com/video/67957799";

    private sealed class NoFiles : ISecureFileStorageService
    {
        public Task<string> SaveSecureImageAsync(Stream fileStream, string originalFileName, long fileSize, string subFolder, CancellationToken ct = default)
            => throw new InvalidOperationException("No file may be written in this test.");

        public Task DeleteUploadedImageAsync(string? url, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class RegisteredNames : IUserDirectory
    {
        public Task<string?> GetEmailAsync(string userId, CancellationToken ct = default) => Task.FromResult<string?>($"{userId}@academy.test");
        public Task<IReadOnlyList<string>> GetEmailsInRoleAsync(string role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<(string? FullNameEn, string? FullNameAr)> GetDisplayNamesAsync(string userId, CancellationToken ct = default)
            => Task.FromResult<(string?, string?)>(($"Full {userId}", $"الاسم {userId}"));
    }

    private static async Task<(Guid CourseId, Guid CategoryId, Guid InstructorId)> SeedAsync(AppDbContext db, CourseStatus status)
    {
        foreach (var id in new[] { "owner-id", "other-id", "student-a" })
            db.Users.Add(new ApplicationUser { Id = id, UserName = $"{id}@academy.test", Email = $"{id}@academy.test" });

        var category = new Category("Engineering", "الهندسة", "engineering");
        var owner = new InstructorProfile("Owner", "المالك", "T", "ل", "B", "ن", "B", "ن", "/o.jpg", "owner-id");
        var other = new InstructorProfile("Other", "آخر", "T", "ل", "B", "ن", "B", "ن", "/x.jpg", "other-id");
        db.AddRange(category, owner, other);
        var course = new Course("Course Title", "عنوان الدورة", "course-slug", "Valid description for the course.", "وصف صالح للدورة هنا.",
            100m, "/thumb.jpg", Video, category.Id, owner.Id, true, 0, 60, status);
        db.Add(course);
        await db.SaveChangesAsync();
        return (course.Id, category.Id, owner.Id);
    }

    // What the admin form posts: no instructor, no link, no "Popular".
    private static UpdateCourseCommand AdminForm(Guid courseId, Guid categoryId, string title, decimal price, byte[]? version)
        => new(courseId, title, "عنوان الدورة", null, "Valid description for the course.", "وصف صالح للدورة هنا.",
            price, "/thumb.jpg", Video, categoryId, RowVersion: version);

    private static async Task<byte[]> OpenFormAsync(SqliteTestDatabase database, Guid courseId)
    {
        await using var db = database.NewContext();
        return (await new GetCourseForAdminEditQueryHandler(db, TestUser.Admin()).Handle(new GetCourseForAdminEditQuery(courseId), default)).RowVersion;
    }

    [Theory]
    [InlineData(CourseStatus.Draft)]
    [InlineData(CourseStatus.PendingReview)]
    [InlineData(CourseStatus.Published)]
    [InlineData(CourseStatus.Archived)]
    public async Task AdminEdit_KeepsTheCourseStatus_AndTheOwnerLinkAndPopular(CourseStatus status)
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid courseId, categoryId, ownerId;
        await using (var db = database.NewContext()) (courseId, categoryId, ownerId) = await SeedAsync(db, status);
        var version = await OpenFormAsync(database, courseId);

        await using (var db = database.NewContext())
            await new UpdateCourseCommandHandler(db, TestUser.Admin(), new NoFiles())
                .Handle(AdminForm(courseId, categoryId, "Renamed Title", 80m, version), default);

        await using (var db = database.NewContext())
        {
            var saved = await db.Courses.AsNoTracking().SingleAsync();
            Assert.Equal("Renamed Title", saved.TitleEn);
            Assert.Equal(80m, saved.Price);
            Assert.Equal(status, saved.Status); // a published course is not sent back to review by the admin
            Assert.Equal(ownerId, saved.InstructorProfileId);
            Assert.Equal("course-slug", saved.Slug);
            Assert.True(saved.IsPopular);
        }
    }

    [Fact]
    public async Task AdminEdit_WithAFormOpenedBeforeAnotherSave_IsRefused_AndOverwritesNothing()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid courseId, categoryId;
        await using (var db = database.NewContext()) (courseId, categoryId, _) = await SeedAsync(db, CourseStatus.Published);
        var staleVersion = await OpenFormAsync(database, courseId);

        // The instructor saves first (their form was opened on the same version).
        await using (var db = database.NewContext())
            await new UpdateCourseCommandHandler(db, TestUser.Instructor("owner-id"), new NoFiles())
                .Handle(AdminForm(courseId, categoryId, "Instructor Title", 100m, staleVersion), default);

        await using (var db = database.NewContext())
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
                new UpdateCourseCommandHandler(db, TestUser.Admin(), new NoFiles())
                    .Handle(AdminForm(courseId, categoryId, "Admin Title", 80m, staleVersion), default).AsTask());

        await using (var db = database.NewContext())
        {
            var saved = await db.Courses.AsNoTracking().SingleAsync();
            Assert.Equal("Instructor Title", saved.TitleEn);
            Assert.Equal(100m, saved.Price);
        }
    }

    [Fact]
    public async Task AdminEdit_WithoutAVersion_IsRefused()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid courseId, categoryId;
        await using (var db = database.NewContext()) (courseId, categoryId, _) = await SeedAsync(db, CourseStatus.Published);

        await using var edit = database.NewContext();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            new UpdateCourseCommandHandler(edit, TestUser.Admin(), new NoFiles())
                .Handle(AdminForm(courseId, categoryId, "No Version", 80m, null), default).AsTask());
    }

    [Fact]
    public async Task AnInstructor_CannotOpenTheAdminEditForm_NotEvenOnTheirOwnCourse()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid courseId;
        await using (var db = database.NewContext()) (courseId, _, _) = await SeedAsync(db, CourseStatus.Published);

        await using var read = database.NewContext();
        foreach (var user in new[] { TestUser.Instructor("owner-id"), TestUser.Instructor("other-id"), TestUser.Student("student-a") })
            await Assert.ThrowsAsync<NotFoundException>(() =>
                new GetCourseForAdminEditQueryHandler(read, user).Handle(new GetCourseForAdminEditQuery(courseId), default).AsTask());
    }

    [Fact]
    public async Task AnInstructor_OfAnotherCourse_IsStillRefusedTheUpdate()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid courseId, categoryId;
        await using (var db = database.NewContext()) (courseId, categoryId, _) = await SeedAsync(db, CourseStatus.Published);
        var version = await OpenFormAsync(database, courseId);

        await using (var db = database.NewContext())
            await Assert.ThrowsAsync<NotFoundException>(() =>
                new UpdateCourseCommandHandler(db, TestUser.Instructor("other-id"), new NoFiles())
                    .Handle(AdminForm(courseId, categoryId, "Hijacked", 1m, version), default).AsTask());

        await using (var db = database.NewContext())
            Assert.Equal("Course Title", (await db.Courses.AsNoTracking().SingleAsync()).TitleEn);
    }

    [Fact]
    public async Task TheAdminEditForm_OfAMissingCourse_IsNotFound()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var db = database.NewContext();
        await Assert.ThrowsAsync<NotFoundException>(() =>
            new GetCourseForAdminEditQueryHandler(db, TestUser.Admin()).Handle(new GetCourseForAdminEditQuery(Guid.NewGuid()), default).AsTask());
    }

    [Fact]
    public async Task APriceChangedByTheAdmin_IsTheOneChargedAtPaymentTime()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid courseId, categoryId;
        await using (var db = database.NewContext()) (courseId, categoryId, _) = await SeedAsync(db, CourseStatus.Published);

        // The student opened the checkout page at 100; the admin then changes the price to 60.
        var version = await OpenFormAsync(database, courseId);
        await using (var db = database.NewContext())
            await new UpdateCourseCommandHandler(db, TestUser.Admin(), new NoFiles())
                .Handle(AdminForm(courseId, categoryId, "Course Title", 60m, version), default);

        await using (var db = database.NewContext())
            await new ProcessCourseCheckoutCommandHandler(db, new RegisteredNames(), TestClock.New(), UnlimitedThrottle.Instance, TestUser.Student("student-a"))
                .Handle(new ProcessCourseCheckoutCommand("student-a", "student-a@academy.test", courseId, null), default);

        await using (var db = database.NewContext())
            Assert.Equal(60m, (await db.Orders.AsNoTracking().SingleAsync()).Amount);
    }
}
