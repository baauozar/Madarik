using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Madarik.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>Course status rules in the entity, and the default status is draft.</summary>
public sealed class CourseStatusRulesTests
{
    private static Course NewCourse(CourseStatus? status = null) => status is null
        ? new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            10m, "/t.jpg", "https://player.vimeo.com/video/67957799", Guid.NewGuid(), Guid.NewGuid())
        : new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            10m, "/t.jpg", "https://player.vimeo.com/video/67957799", Guid.NewGuid(), Guid.NewGuid(), status: status.Value);

    [Fact]
    public void NewCourse_IsADraft() => Assert.Equal(CourseStatus.Draft, NewCourse().Status);

    [Fact]
    public void EmptyCourse_CannotBePublished_NorSubmitted()
    {
        var course = NewCourse();
        Assert.Throws<BusinessRuleException>(() => course.ChangeStatusByAdmin(CourseStatus.Published));
        Assert.Throws<BusinessRuleException>(() => course.SubmitForReview());
        Assert.Equal(CourseStatus.Draft, course.Status);

        course.ChangeStatusByAdmin(CourseStatus.Archived); // not publishing: no curriculum needed
        Assert.Equal(CourseStatus.Archived, course.Status);
    }

    [Fact]
    public async Task CourseWithALecture_CanBeSubmitted_ButNotTwice()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"Status_{Guid.NewGuid():N}").Options);
        var course = NewCourse();
        var section = new CourseSection(course.Id, "S", "ق", 1);
        db.AddRange(course, section, new CourseLecture(section.Id, "L", "د", "05:00", 1, false));
        await db.SaveChangesAsync();

        var loaded = await db.Courses.Include(c => c.Sections).ThenInclude(s => s.Lectures).SingleAsync();
        loaded.SetAdminReviewNotes("fix the intro");
        loaded.SubmitForReview();
        Assert.Equal(CourseStatus.PendingReview, loaded.Status);
        Assert.Null(loaded.AdminReviewNotes);
        Assert.Throws<BusinessRuleException>(() => loaded.SubmitForReview());

        loaded.ChangeStatusByAdmin(CourseStatus.Published);
        Assert.Equal(CourseStatus.Published, loaded.Status);
    }

    [Fact]
    public async Task PublishingADraft_ClearsTheOldRejectionNotes_AndAnArchivedCourseCanBeResubmitted()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"Status_{Guid.NewGuid():N}").Options);
        var course = NewCourse();
        var section = new CourseSection(course.Id, "S", "ق", 1);
        db.AddRange(course, section, new CourseLecture(section.Id, "L", "د", "05:00", 1, false));
        await db.SaveChangesAsync();
        var loaded = await db.Courses.Include(c => c.Sections).ThenInclude(s => s.Lectures).SingleAsync();

        loaded.SetAdminReviewNotes("fix the intro");
        loaded.ChangeStatusByAdmin(CourseStatus.Published); // the admin publishes the draft directly
        Assert.Null(loaded.AdminReviewNotes);

        loaded.ChangeStatusByAdmin(CourseStatus.Archived);
        loaded.SubmitForReview();
        Assert.Equal(CourseStatus.PendingReview, loaded.Status);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("   no ", false)]
    [InlineData("Add a quiz to section 2.", true)]
    public void ReturningACourseToDraft_NeedsAReason(string? notes, bool valid)
    {
        var validator = new Madarik.Application.Features.Courses.Commands.ChangeStatus.ChangeCourseStatusCommandValidator();
        var result = validator.Validate(new Madarik.Application.Features.Courses.Commands.ChangeStatus.ChangeCourseStatusCommand(
            Guid.NewGuid(), CourseStatus.Draft, notes, RowVersion: null));
        Assert.Equal(valid, result.IsValid);

        // publishing and archiving need no reason
        Assert.True(validator.Validate(new Madarik.Application.Features.Courses.Commands.ChangeStatus.ChangeCourseStatusCommand(
            Guid.NewGuid(), CourseStatus.Archived, null, RowVersion: null)).IsValid);
    }
}
