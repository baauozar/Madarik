using System.Net;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// Through the running site: the admin inbox and composer refuse a student, another student's
/// thread answers 404, and a signed-in contact post naming someone else's order stores nothing.
/// </summary>
public sealed class StudentMessagesThroughTheSiteTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    private async Task<Guid> MessageFromAsync(string student)
    {
        var id = Guid.Empty;
        await site.WithDbAsync(async db =>
        {
            var message = ContactMessage.FromStudent(student, "Sender", "sender@mail.org", "Refund", "Please refund my order.",
                ContactMessageTopic.Refund, null);
            db.ContactMessages.Add(message);
            await db.SaveChangesAsync();
            id = message.Id;
        });
        return id;
    }

    [Theory]
    [InlineData("/admin/mail/compose")]
    [InlineData("/admin/mail/sent")]
    [InlineData("/admin/messages")]
    public async Task AC19_3_TheAdminInboxAndComposer_RefuseAStudent(string path)
    {
        var student = await site.CreateUserAsync("Reader", "قارئ");
        using var browser = site.Browser(student, AppRoles.Student);

        var response = await browser.GetAsync(path);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
    }

    [Fact]
    public async Task AC19_3_AnAdminMessagePage_RefusesAStudent()
    {
        var student = await site.CreateUserAsync("Reader", "قارئ");
        var messageId = await MessageFromAsync(student);
        using var browser = site.Browser(student, AppRoles.Student);

        var response = await browser.GetAsync($"/admin/messages/details/{messageId}");

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
    }

    [Fact]
    public async Task AC19_6_AnotherStudentsThread_IsNotFound()
    {
        var owner = await site.CreateUserAsync("Owner", "مالك");
        var other = await site.CreateUserAsync("Other", "آخر");
        var messageId = await MessageFromAsync(owner);
        using var browser = site.Browser(other, AppRoles.Student);

        var response = await browser.GetAsync($"/student/messages/{messageId}");

        // The site's not-found answer (GlobalExceptionHandler): the 404 page, the same as a thread that never existed.
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/error/404", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task AC19_1_ASignedInContactPost_NamingSomeoneElsesOrder_IsShownAgainWithTheFieldError_AndStoresNothing()
    {
        var owner = await site.CreateUserAsync("Buyer", "مشتر");
        var student = await site.CreateUserAsync("Asker", "سائل");
        var instructor = await site.CreateInstructorWithProfileAsync();
        var foreignOrder = Guid.Empty;
        await site.WithDbAsync(async db =>
        {
            var profile = await db.InstructorProfiles.SingleAsync(p => p.ApplicationUserId == instructor);
            var category = new Category($"Cat {Guid.NewGuid():N}", "تصنيف", $"cat-{Guid.NewGuid():N}");
            var course = new Course("Paid course", "دورة", $"paid-{Guid.NewGuid():N}", "Valid description here.", "وصف صالح هنا.",
                100m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, profile.Id, false, 0, 1, CourseStatus.Published);
            var order = new Order(owner, course.Id, 100m, "buyer@test.local");
            order.MarkAsPaid($"DEMO-{Guid.NewGuid():N}", TestClock.NowUtc.AddDays(-1));
            db.AddRange(category, course, order);
            await db.SaveChangesAsync();
            foreignOrder = order.Id;
        });
        using var browser = site.BrowserWithAccountClaims(student, AppRoles.Student);
        var page = await browser.GetStringAsync("/contact");

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(page),
            ["Topic"] = nameof(ContactMessageTopic.Refund),
            ["OrderId"] = foreignOrder.ToString(),
            ["Subject"] = "Refund request",
            ["Message"] = "Please refund this order, it was a mistake."
        });
        using var response = await browser.PostAsync("/contact", content);

        // ValidationExceptionFilter re-renders the form with what was typed; the error is the one for any unusable order.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Please refund this order, it was a mistake.", await response.Content.ReadAsStringAsync());
        await site.WithDbAsync(async db =>
            Assert.False(await db.ContactMessages.IgnoreQueryFilters().AnyAsync(m => m.SenderUserId == student)));
    }
}
