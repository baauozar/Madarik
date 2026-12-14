// Product: admin review of ratings, the coupon code marker in the preview, enrolment for student accounts only, and validation messages in the interface language.
using System.Reflection;
using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Checkout;
using Madarik.Application.Features.Courses.Commands.CreateReview;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

public sealed class ProductFlowTests
{
    private static AppDbContext NewDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase($"Madarik_Product_{Guid.NewGuid():N}").Options);

    private static async Task<(AppDbContext Db, Course Course, InstructorProfile Instructor)> SeedCourseAsync()
    {
        var db = NewDb();
        var category = new Category("Eng", "هندسة", "eng");
        var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", "inst");
        await db.Categories.AddAsync(category);
        await db.InstructorProfiles.AddAsync(instructor);
        var course = new Course("Course", "دورة", "course", "Valid description.", "وصف صالح للدورة.",
            200m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, true, 0, 60, CourseStatus.Published);
        await db.Courses.AddAsync(course);
        await db.SaveChangesAsync();
        return (db, course, instructor);
    }

    [Fact]
    public async Task AdminDeletesReview_HidesIt_AndRecountsCourseAndInstructorRating()
    {
        var (db, course, instructor) = await SeedCourseAsync();
        await db.Enrollments.AddAsync(new Enrollment("s1", course.Id, "S1", "ط1"));
        await db.Enrollments.AddAsync(new Enrollment("s2", course.Id, "S2", "ط2"));
        await db.SaveChangesAsync();

        var create = new CreateCourseReviewCommandHandler(db, TestUser.Student("s1"));
        var spam = await create.Handle(new CreateCourseReviewCommand(course.Id, "s1", "S1", 1, "Spam spam spam"), default);
        await create.Handle(new CreateCourseReviewCommand(course.Id, "s2", "S2", 5, "Great course"), default);
        Assert.Equal(2, (await db.Courses.SingleAsync()).ReviewsCount);
        Assert.Equal(3m, (await db.InstructorProfiles.SingleAsync()).AverageRating);

        var slug = await new DeleteCourseReviewCommandHandler(db).Handle(new DeleteCourseReviewCommand(spam), default);

        Assert.Equal(course.Slug, slug);
        Assert.Equal(1, (await db.Courses.SingleAsync()).ReviewsCount);
        Assert.Equal(5m, (await db.InstructorProfiles.SingleAsync(i => i.Id == instructor.Id)).AverageRating);
        var page = await new GetAdminReviewsPageQueryHandler(db).Handle(new GetAdminReviewsPageQuery(), default);
        Assert.Equal("Great course", Assert.Single(page.Items).Comment);
    }

    [Fact]
    public async Task AdminDeleteReview_UnknownId_ReturnsNull()
    {
        var (db, _, _) = await SeedCourseAsync();
        Assert.Null(await new DeleteCourseReviewCommandHandler(db).Handle(new DeleteCourseReviewCommand(Guid.NewGuid()), default));
    }

    [Fact]
    public async Task CheckoutPreview_FlagsAttemptedCode_WithoutBuildingEnglishText()
    {
        var (db, course, _) = await SeedCourseAsync();
        var handler = new GetCheckoutPreviewQueryHandler(db, TestClock.New(), TestUser.Student("s"));

        var none = await handler.Handle(new GetCheckoutPreviewQuery(course.Id, null, "s@academy.test"), default);
        Assert.False(none.CouponAttempted);

        var bad = await handler.Handle(new GetCheckoutPreviewQuery(course.Id, "NOPE", "s@academy.test"), default);
        Assert.True(bad.CouponAttempted);
        Assert.False(bad.IsCouponValid);
    }

    [Fact]
    public void Checkout_IsLimitedToStudentAccounts()
    {
        var attr = typeof(CheckoutController).GetCustomAttributes<AuthorizeAttribute>().Single();
        Assert.Equal("StudentOnly", attr.Policy);
    }
}
