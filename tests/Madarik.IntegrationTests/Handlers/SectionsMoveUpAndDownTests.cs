using Madarik.Application.Common.Exceptions;
using Madarik.Application.Features.Courses.Commands.Curriculum;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// The builder's order was a typed number. Sections now move one place up or down: the course is renumbered 1..n
/// (old duplicate orders included), the edge changes nothing, and a published course goes back to review.
/// </summary>
public sealed class SectionsMoveUpAndDownTests
{
    private const string Owner = "owner";

    private static async Task<(AppDbContext Db, Course Course, CourseSection First, CourseSection Second, CourseSection Third)> SeedAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"MoveSection_{Guid.NewGuid():N}").Options);
        var category = new Category("Eng", "هندسة", "eng");
        var owner = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", null, Owner);
        var course = new Course("Course", "دورة", "course", "Valid description.", "وصف صالح للدورة.",
            0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, owner.Id, false, 0, 60, CourseStatus.Published);
        // Two sections typed with the same order, as older data has.
        var first = new CourseSection(course.Id, "One", "واحد", 1);
        var second = new CourseSection(course.Id, "Two", "اثنان", 2);
        var third = new CourseSection(course.Id, "Three", "ثلاثة", 2);
        // The tie breaks on the id; two UUID v7 ids made in the same millisecond have random low bits, so fix their order.
        (second.Id, third.Id) = (Guid.Parse("00000000-0000-7000-8000-000000000002"), Guid.Parse("00000000-0000-7000-8000-000000000003"));
        db.AddRange(category, owner, course, first, second, third);
        await db.SaveChangesAsync();
        return (db, course, first, second, third);
    }

    private static async Task<string[]> OrderAsync(AppDbContext db)
        => await db.CourseSections.AsNoTracking().OrderBy(s => s.DisplayOrder).ThenBy(s => s.Id).Select(s => s.TitleEn).ToArrayAsync();

    [Fact]
    public async Task ASection_MovesUp_AndTheCourseIsRenumbered()
    {
        var (db, course, _, second, _) = await SeedAsync();

        Assert.True(await new MoveSectionCommandHandler(db, TestUser.Instructor(Owner)).Handle(new MoveSectionCommand(second.Id, MoveDirection.Up, null), default));

        Assert.Equal(["Two", "One", "Three"], await OrderAsync(db));
        Assert.Equal(new[] { 1, 2, 3 }, await db.CourseSections.AsNoTracking().OrderBy(s => s.DisplayOrder).Select(s => s.DisplayOrder).ToArrayAsync());
        Assert.Equal(CourseStatus.PendingReview, (await db.Courses.AsNoTracking().SingleAsync(c => c.Id == course.Id)).Status);
    }

    [Fact]
    public async Task TheFirstSection_CannotMoveUp_AndNothingChanges()
    {
        var (db, course, first, _, _) = await SeedAsync();

        Assert.False(await new MoveSectionCommandHandler(db, TestUser.Instructor(Owner)).Handle(new MoveSectionCommand(first.Id, MoveDirection.Up, null), default));

        Assert.Equal(CourseStatus.Published, (await db.Courses.AsNoTracking().SingleAsync(c => c.Id == course.Id)).Status);
    }

    [Fact]
    public async Task AnotherInstructor_IsToldNotFound()
    {
        var (db, _, first, _, _) = await SeedAsync();

        await Assert.ThrowsAsync<NotFoundException>(() =>
            new MoveSectionCommandHandler(db, TestUser.Instructor("someone-else")).Handle(new MoveSectionCommand(first.Id, MoveDirection.Down, null), default).AsTask());
        Assert.Equal(["One", "Two", "Three"], await OrderAsync(db));
    }

    [Fact]
    public void AnUnknownDirection_IsRefusedByTheValidator()
        => Assert.False(new MoveSectionCommandValidator().Validate(new MoveSectionCommand(Guid.NewGuid(), (MoveDirection)5, null)).IsValid);
}
