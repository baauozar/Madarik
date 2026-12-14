using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Models;
using Madarik.Application.Features.Courses.Commands.CreateCourse;
using Madarik.Application.Features.Courses.Commands.UpdateCourse;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;
using ValidationException = Madarik.Application.Common.Exceptions.ValidationException;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// The course slug is stable: the edit form does not send the slug, so every instructor save used to replace it with the raw English title.
/// A duplicate slug is rejected with a message instead of the save failing with a 500 error from the unique index.
/// </summary>
public sealed class CourseSlugTests
{
    private const string Video = "https://player.vimeo.com/video/67957799";

    private static async Task<(Guid CategoryId, Course First, Course Second)> SeedAsync(SqliteTestDatabase database)
    {
        await using var db = database.NewContext();
        db.Users.Add(new ApplicationUser { Id = "instructor-id", UserName = "i@academy.test", Email = "i@academy.test" });
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", "/i.jpg", "instructor-id");
        var first = new Course("Clean Code", "كود نظيف", "clean-code", "Valid description here.", "وصف صالح هنا.",
            10m, "/t.jpg", Video, category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
        var second = new Course("Testing", "الاختبارات", "testing", "Valid description here.", "وصف صالح هنا.",
            10m, "/t.jpg", Video, category.Id, instructor.Id, false, 0, 60, CourseStatus.Draft);
        db.AddRange(category, instructor, first, second);
        await db.SaveChangesAsync();
        return (category.Id, first, second);
    }

    private static UpdateCourseCommand Edit(Course course, Guid categoryId, string title, string? slug)
        => new(course.Id, title, "عنوان", slug, "Valid description here.", "وصف صالح هنا.",
            10m, "/t.jpg", Video, categoryId, RowVersion: course.EditVersion.ToByteArray());

    [Fact]
    public async Task InstructorEdit_WithoutASlug_KeepsTheCourseLink()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var (categoryId, first, _) = await SeedAsync(database);

        await using (var db = database.NewContext())
            await new UpdateCourseCommandHandler(db, TestUser.Instructor("instructor-id"), new NoFileStorage())
                .Handle(Edit(first, categoryId, "Clean Code: The Complete Guide", slug: null), default);

        await using var check = database.NewContext();
        Assert.Equal("clean-code", (await check.Courses.SingleAsync(c => c.Id == first.Id)).Slug);
    }

    [Fact]
    public async Task ACustomSlug_IsNormalised()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var (categoryId, first, _) = await SeedAsync(database);

        await using (var db = database.NewContext())
            await new UpdateCourseCommandHandler(db, TestUser.Admin(), new NoFileStorage())
                .Handle(Edit(first, categoryId, "Clean Code", "  Clean Code 2026! "), default);

        await using var check = database.NewContext();
        Assert.Equal("clean-code-2026", (await check.Courses.SingleAsync(c => c.Id == first.Id)).Slug);
    }

    [Fact]
    public async Task ASlugTakenByAnotherCourse_IsARuleError_NotADatabaseError()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var (categoryId, _, second) = await SeedAsync(database);

        await using var db = database.NewContext();
        var refused = await Assert.ThrowsAsync<ValidationException>(() => new UpdateCourseCommandHandler(db, TestUser.Admin(), new NoFileStorage())
            .Handle(Edit(second, categoryId, "Testing", "clean-code"), default).AsTask());
        Assert.Equal(["TitleEn"], refused.Errors.Keys);
    }

    [Fact]
    public async Task ASlugHeldOnlyByADeletedCourse_IsFree()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var (categoryId, first, second) = await SeedAsync(database);
        await using (var db = database.NewContext())
        {
            (await db.Courses.SingleAsync(c => c.Id == first.Id)).MarkDeleted();
            await db.SaveChangesAsync();
        }

        await using (var db = database.NewContext())
            await new UpdateCourseCommandHandler(db, TestUser.Admin(), new NoFileStorage())
                .Handle(Edit(second, categoryId, "Testing", "clean-code"), default);

        await using var check = database.NewContext();
        Assert.Equal("clean-code", (await check.Courses.SingleAsync(c => c.Id == second.Id)).Slug);
    }

    // ───── one rule for the stored link (Course.SlugToStore), reachable without a database ─────

    [Theory]
    [InlineData("  Clean Code 2026! ", "Ignored title", null, "clean-code-2026")]   // typed: normalised
    [InlineData(null, "Clean Code", null, "clean-code")]                           // none typed, new course: from the title
    [InlineData("   ", "Clean Code", null, "clean-code")]
    [InlineData(null, "Clean Code: The Guide", "clean-code", "clean-code")]         // none typed, existing course: link stays
    public void TheSlugToStore_IsCustomElseCurrentElseTitle(string? requested, string title, string? current, string expected)
        => Assert.Equal(expected, Course.SlugToStore(requested, title, current));

    [Theory]
    [InlineData("!!!", "Clean Code", "clean-code")]   // typed but nothing usable: refused, never a silent switch to the title
    [InlineData(null, "###", null)]                    // a title of symbols only cannot make a link
    public void AnEmptyResult_IsARuleError(string? requested, string title, string? current)
        => Assert.Throws<BusinessRuleException>(() => Course.SlugToStore(requested, title, current));

    [Fact]
    public void ASymbolsOnlySlug_OnAnEdit_IsRefused_AndTheCourseStaysAsItWas()
    {
        var course = new Course("Clean Code", "كود نظيف", "clean-code", "Valid description here.", "وصف صالح هنا.",
            10m, "/t.jpg", Video, Guid.NewGuid(), Guid.NewGuid());

        Assert.Throws<BusinessRuleException>(() => course.UpdateDetails("Renamed", "معدّل", "!!!", "Valid description here.",
            "وصف صالح هنا.", 10m, "/t.jpg", Video, course.CategoryId, course.InstructorProfileId, false));

        Assert.Equal("clean-code", course.Slug);
        Assert.Equal("Clean Code", course.TitleEn);
    }

    [Fact]
    public void AnArabicOnlyTitle_KeepsAnArabicLink_AndAnEmptyOneIsAllowed()
    {
        Assert.Equal("كود-نظيف", Course.ArabicSlugToStore(null, "كود نظيف"));
        Assert.Equal(string.Empty, Course.ArabicSlugToStore(null, "!!!"));
    }

    // ───── create: the stored link is the one checked, and a failed save deletes the new cover ─────

    private sealed class RecordingStorage(Func<Task>? onSave = null) : ISecureFileStorageService
    {
        public List<string> Saved { get; } = [];
        public List<string?> Deleted { get; } = [];

        public async Task<string> SaveSecureImageAsync(Stream fileStream, string originalFileName, long fileSize, string subFolder, CancellationToken ct = default)
        {
            var url = $"/uploads/{subFolder}/{Guid.NewGuid():N}.png";
            Saved.Add(url);
            if (onSave is not null)
                await onSave();
            return url;
        }

        public Task DeleteUploadedImageAsync(string? url, CancellationToken ct = default)
        {
            Deleted.Add(url);
            return Task.CompletedTask;
        }
    }

    private static CreateCourseCommand NewCourse(Guid categoryId, string title, string? slug = null, bool withCover = false) => new()
    {
        TitleEn = title,
        TitleAr = "عنوان جديد",
        CustomSlugEn = slug,
        DescriptionEn = "Valid description here.",
        DescriptionAr = "وصف صالح هنا.",
        Price = 10m,
        PromoVideoEmbedUrl = Video,
        CategoryId = categoryId,
        ThumbnailUpload = withCover ? new FileUpload(new MemoryStream([1, 2, 3]), "cover.png", 3, "image/png") : null,
    };

    [Fact]
    public async Task CreatingWithASymbolsOnlySlug_IsARuleError_BeforeAnyUpload()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var (categoryId, _, _) = await SeedAsync(database);
        var storage = new RecordingStorage();

        await using var db = database.NewContext();
        await Assert.ThrowsAsync<BusinessRuleException>(() => new CreateCourseCommandHandler(db, TestUser.Instructor("instructor-id"), storage, database.Clock)
            .Handle(NewCourse(categoryId, "Clean Code", slug: "!!!", withCover: true), default).AsTask());
        Assert.Empty(storage.Saved);
    }

    [Fact]
    public async Task CreatingWithATakenSlug_IsARuleError_AndNothingIsUploaded()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var (categoryId, _, _) = await SeedAsync(database);
        var storage = new RecordingStorage();

        await using var db = database.NewContext();
        var refused = await Assert.ThrowsAsync<ValidationException>(() => new CreateCourseCommandHandler(db, TestUser.Instructor("instructor-id"), storage, database.Clock)
            .Handle(NewCourse(categoryId, "Clean Code", withCover: true), default).AsTask());
        Assert.Equal(["TitleEn"], refused.Errors.Keys);
        Assert.Empty(storage.Saved);
    }

    /// <summary>Audit R3: only the Arabic title collides; the refusal is on that field and speaks of the title, not a link.</summary>
    [Fact]
    public async Task OnlyTheArabicTitleTaken_IsRefusedOnTheArabicTitleField()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var (categoryId, _, _) = await SeedAsync(database);

        await using var db = database.NewContext();
        var refused = await Assert.ThrowsAsync<ValidationException>(() => new CreateCourseCommandHandler(db, TestUser.Instructor("instructor-id"), new RecordingStorage(), database.Clock)
            .Handle(NewCourse(categoryId, "Refactoring Basics") with { TitleAr = "كود نظيف" }, default).AsTask());

        var message = Assert.Single(Assert.Single(refused.Errors, e => e.Key == "TitleAr").Value);
        Assert.Single(refused.Errors);
        Assert.DoesNotContain("link", message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// /courses/{slug} matches either link, so an Arabic link equal to another course's English link made that address
    /// open whichever row the database returned first. Each new link is checked against both columns.
    /// </summary>
    [Fact]
    public async Task AnArabicLinkEqualToAnotherCoursesEnglishLink_IsRefused()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var (categoryId, _, _) = await SeedAsync(database);   // "clean-code" / "كود-نظيف"

        await using var db = database.NewContext();
        var refused = await Assert.ThrowsAsync<ValidationException>(() => new CreateCourseCommandHandler(db, TestUser.Instructor("instructor-id"), new RecordingStorage(), database.Clock)
            .Handle(NewCourse(categoryId, "Refactoring Basics") with { TitleAr = "Clean Code" }, default).AsTask());

        Assert.Equal(["TitleAr"], refused.Errors.Keys);
    }

    [Fact]
    public async Task ASaveThatFailsAfterTheUpload_DeletesTheNewCover()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var (categoryId, first, _) = await SeedAsync(database);
        // Another request takes the same link between the check and the save (the unique index refuses the second one).
        var storage = new RecordingStorage(async () =>
        {
            await using var other = database.NewContext();
            other.Add(new Course("Race Course", "سباق", "race-course", "Valid description here.", "وصف صالح هنا.",
                10m, "/t.jpg", Video, categoryId, first.InstructorProfileId));
            await other.SaveChangesAsync();
        });

        await using var db = database.NewContext();
        await Assert.ThrowsAsync<DbUpdateException>(() => new CreateCourseCommandHandler(db, TestUser.Instructor("instructor-id"), storage, database.Clock)
            .Handle(NewCourse(categoryId, "Race Course", withCover: true), default).AsTask());

        var cover = Assert.Single(storage.Saved);
        Assert.Equal(cover, Assert.Single(storage.Deleted));
    }

    [Fact]
    public async Task TheArabicSlugCheck_IsSkippedWhenEmpty()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var (categoryId, _, _) = await SeedAsync(database);
        await using (var db = database.NewContext())
        {
            var legacy = await db.Courses.SingleAsync(c => c.Slug == "testing");
            legacy.SetArabicSlug("!!!");   // an older course with no Arabic link
            await db.SaveChangesAsync();
        }

        await using (var db = database.NewContext())
            await new CreateCourseCommandHandler(db, TestUser.Instructor("instructor-id"), new NoFileStorage(), database.Clock)
                .Handle(new CreateCourseCommand
                {
                    TitleEn = "Brand New Course",
                    TitleAr = "!!!",
                    DescriptionEn = "Valid description here.",
                    DescriptionAr = "وصف صالح هنا.",
                    Price = 10m,
                    PromoVideoEmbedUrl = Video,
                    CategoryId = categoryId,
                }, default);

        await using var check = database.NewContext();
        Assert.Equal(2, await check.Courses.CountAsync(c => c.SlugAr == ""));
    }

    [Fact]
    public void TheInstructorCourseForm_HasNoLinkFields()
    {
        var form = typeof(Madarik.WebUI.Models.Courses.CourseDetailsFormViewModel);
        Assert.Null(form.GetProperty("SlugEn"));
        Assert.Null(form.GetProperty("SlugAr"));
    }
}
