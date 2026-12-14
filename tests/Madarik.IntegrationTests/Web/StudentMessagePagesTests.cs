using System.Net;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// The student's message pages and the signed-in contact form through the running site: the list
/// and the thread are private to the sender, the reply is the only value written as markup, and a student's contact form
/// asks for the topic instead of the name and the email.
/// </summary>
public sealed class StudentMessagePagesTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    private const string Subject = "<b>Question</b> about \"week 2\" & more";

    private async Task<(string Owner, Guid MessageId)> SeedThreadAsync(string replyBody)
    {
        var owner = await site.CreateUserAsync("Sara Nasser", "سارة ناصر");
        var message = ContactMessage.FromStudent(owner, "Sara Nasser", "sara@test.local", Subject,
            "Line one of my question.\nLine two with <i>tags</i>.", ContactMessageTopic.CourseQuestion, null);
        await site.WithDbAsync(async db =>
        {
            db.ContactMessages.Add(message);
            db.OfficialEmails.Add(new OfficialEmail(
                "admin-id", "sara@test.local", "Re: your question", replyBody, MailLanguage.English, MailDirection.LeftToRight,
                OutboxPriority.Normal, false, Guid.NewGuid(), message.Id, null));
            await db.SaveChangesAsync();
            message.MarkReplied();
            await db.SaveChangesAsync();
        });
        return (owner, message.Id);
    }

    [Fact]
    public async Task ThreadPage_ShowsTypedHtmlInAReplyAndSubjectAsText()
    {
        var (owner, id) = await SeedThreadAsync("# Week 2\nSee **the notes** and <script>alert(1)</script> now.");
        using var student = site.Browser(owner, AppRoles.Student).InEnglish();

        var html = await student.GetStringAsync($"/student/messages/{id}");

        // The reply is the renderer's markup: its own heading and bold are real tags, typed HTML is text.
        Assert.Contains("<h3>Week 2</h3>", html, StringComparison.Ordinal);
        Assert.Contains("<strong>the notes</strong>", html, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>alert(1)", html, StringComparison.Ordinal);
        // The subject and the student's own text are encoded by Razor.
        Assert.Contains("&lt;b&gt;Question&lt;/b&gt; about", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>Question</b>", html, StringComparison.Ordinal);
        Assert.Contains("Line two with &lt;i&gt;tags&lt;/i&gt;", html, StringComparison.Ordinal);
        Assert.Contains("Reply from the team", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/contact\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThreadPage_OfAnotherStudent_IsNotFound()
    {
        var (_, id) = await SeedThreadAsync("Hello.");
        using var other = site.Browser(await site.CreateUserAsync("Omar Saleh", "عمر صالح"), AppRoles.Student).InEnglish();

        // A cross-user read is a NotFoundException: the site answers with its 404 page, never the thread.
        var response = await other.GetAsync($"/student/messages/{id}");
        Assert.Equal("/error/404", response.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync("/error/404")).StatusCode);
    }

    [Fact]
    public async Task ListPage_ShowsOnlyOwnMessages_AndAnEmptyStateForANewStudent()
    {
        var (owner, id) = await SeedThreadAsync("Hello.");
        using var student = site.Browser(owner, AppRoles.Student).InEnglish();
        using var newcomer = site.Browser(await site.CreateUserAsync("Omar Saleh", "عمر صالح"), AppRoles.Student).InEnglish();

        var mine = await student.GetStringAsync("/student/messages");
        var theirs = await newcomer.GetStringAsync("/student/messages");

        Assert.Contains($"href=\"/student/messages/{id}\"", mine, StringComparison.Ordinal);
        Assert.Contains("Replied", mine, StringComparison.Ordinal);
        Assert.DoesNotContain($"/student/messages/{id}", theirs, StringComparison.Ordinal);
        Assert.Contains("No messages", theirs, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ContactPage_ForAStudent_AsksForTheTopic_NotTheNameAndEmail_ButAVisitorKeepsTheOldForm()
    {
        using var student = site.Browser(await site.CreateUserAsync("Sara Nasser", "سارة ناصر"), AppRoles.Student).InEnglish();
        using var visitor = site.Visitor().InEnglish();

        var signedIn = await student.GetStringAsync("/contact");
        var signedOut = await visitor.GetStringAsync("/contact");

        Assert.Contains("name=\"Topic\"", signedIn, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"FullName\"", signedIn, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"Email\"", signedIn, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"Phone\"", signedIn, StringComparison.Ordinal);
        Assert.Contains("maxlength=\"2000\"", signedIn, StringComparison.Ordinal);
        Assert.Contains(">Course question</option>", signedIn, StringComparison.Ordinal);
        Assert.Contains("You have no paid orders to pick.", signedIn, StringComparison.Ordinal);
        Assert.Contains("You can ask for a refund within 14 days", signedIn, StringComparison.Ordinal);

        Assert.Contains("name=\"FullName\"", signedOut, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"Topic\"", signedOut, StringComparison.Ordinal);
        Assert.Contains("maxlength=\"4000\"", signedOut, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ContactPage_ShowsTheOfficeHoursAndTheLeftToRightEmailAddress_InBothLanguages()
    {
        using var english = site.Visitor().InEnglish();
        using var arabic = site.Visitor();

        var en = await english.GetStringAsync("/contact");
        var ar = System.Net.WebUtility.HtmlDecode(await arabic.GetStringAsync("/contact"));

        Assert.Contains("Office hours: Sunday to Thursday, 09:00 to 17:00.", en, StringComparison.Ordinal);
        var address = site.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<Madarik.Application.Common.Options.AppOptions>>().Value.ContactEmail;
        Assert.False(string.IsNullOrWhiteSpace(address));
        Assert.Contains($"You can also write to <bdi dir=\"ltr\"><a href=\"mailto:{address}\"", en, StringComparison.Ordinal);
        Assert.Contains("ساعات العمل: من الأحد إلى الخميس، من 09:00 إلى 17:00.", ar, StringComparison.Ordinal);
        Assert.Contains($"يمكنك أيضاً مراسلتنا على <bdi dir=\"ltr\"><a href=\"mailto:{address}\"", ar, StringComparison.Ordinal);
    }
}
