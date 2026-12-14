using System.Net;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// Through the running site: the author's delete posts (antiforgery, signed in) remove their own review, question
/// and reply; the same post by a classmate for someone else's item answers 404 and changes nothing.
/// </summary>
public sealed class OwnItemDeletesThroughTheSiteTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    private sealed record Seeded(string Author, string Classmate, string Slug, Guid LectureId, Guid ReviewId, Guid QuestionId, Guid ReplyId);

    private async Task<Seeded> SeedAsync()
    {
        var instructor = await site.CreateInstructorWithProfileAsync();
        var author = await site.CreateUserAsync("Author", "كاتب");
        var classmate = await site.CreateUserAsync("Mate", "زميل");
        var slug = $"own-items-{Guid.NewGuid():N}";
        Seeded? seeded = null;
        await site.WithDbAsync(async db =>
        {
            var profile = await db.InstructorProfiles.SingleAsync(p => p.ApplicationUserId == instructor);
            var category = new Category($"Cat {Guid.NewGuid():N}", "تصنيف", $"cat-{Guid.NewGuid():N}");
            var course = new Course("Own items course", "دورة", slug, "Valid description here.", "وصف صالح هنا.",
                0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, profile.Id, false, 0, 1, CourseStatus.Published);
            var section = new CourseSection(course.Id, "Section", "قسم", 1);
            var lecture = new CourseLecture(section.Id, "Lesson", "درس", "0:30", 1);
            var review = new CourseReview(course.Id, "Author", null, "A clear course with useful examples", 4, author);
            var question = new LectureQuestion(lecture.Id, author, "Author", 10, "Why does the loop stop early here?");
            var reply = new LectureAnswer(question.Id, author, "Author", false, "Found it, thanks.");
            db.AddRange(category, course, section, lecture, review, question, reply,
                new Enrollment(author, course.Id, "Author", "كاتب"), new Enrollment(classmate, course.Id, "Mate", "زميل"));
            await db.SaveChangesAsync();
            seeded = new Seeded(author, classmate, slug, lecture.Id, review.Id, question.Id, reply.Id);
        });
        return seeded!;
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient browser, Seeded s, string path, Dictionary<string, string> fields)
    {
        var page = await browser.GetStringAsync($"/student/classroom/{s.Slug}/{s.LectureId}");
        fields["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(page);
        fields["courseLectureId"] = s.LectureId.ToString();
        fields["courseSlug"] = s.Slug;
        using var content = new FormUrlEncodedContent(fields);
        return await browser.PostAsync(path, content);
    }

    private static async Task AssertRefusedAsync(HttpClient browser, HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var next = await browser.GetStringAsync(response.Headers.Location!.OriginalString);
        Assert.Matches("<div class=\"toast\" data-type=\"error\"", next);
    }

    [Fact]
    public async Task TheAuthor_DeletesTheirReviewQuestionAndReply()
    {
        var s = await SeedAsync();
        using var browser = site.Browser(s.Author, AppRoles.Student);

        var reply = await PostAsync(browser, s, "/student/classroom/delete-reply", new() { ["lectureAnswerId"] = s.ReplyId.ToString() });
        var question = await PostAsync(browser, s, "/student/classroom/delete-question", new() { ["lectureQuestionId"] = s.QuestionId.ToString() });
        var review = await PostAsync(browser, s, $"/courses/{s.Slug}/review/delete", new() { ["reviewId"] = s.ReviewId.ToString() });

        Assert.Equal(HttpStatusCode.Redirect, reply.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, question.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, review.StatusCode);
        await site.WithDbAsync(async db =>
        {
            Assert.False(await db.CourseReviews.AnyAsync(r => r.Id == s.ReviewId));
            Assert.False(await db.LectureQuestions.AnyAsync(q => q.Id == s.QuestionId));
            Assert.False(await db.LectureAnswers.AnyAsync(a => a.Id == s.ReplyId));
        });
    }

    [Fact]
    public async Task TheDeleteButtons_AppearOnlyOnTheAuthorsOwnItems_AndAskFirst()
    {
        var s = await SeedAsync();
        using var author = site.Browser(s.Author, AppRoles.Student).InEnglish();
        using var classmate = site.Browser(s.Classmate, AppRoles.Student).InEnglish();

        var mine = await author.GetStringAsync($"/student/classroom/{s.Slug}/{s.LectureId}");
        var course = await author.GetStringAsync($"/courses/{s.Slug}");
        var theirs = await classmate.GetStringAsync($"/student/classroom/{s.Slug}/{s.LectureId}");
        var theirCourse = await classmate.GetStringAsync($"/courses/{s.Slug}");

        // Each delete form posts to its own action and its button opens the confirmation with the item's own words.
        Assert.Matches("action=\"/student/classroom/delete-question\"(?s:.*?)data-confirm-submit(?s:.*?)Delete your question\\?", mine);
        Assert.Matches("action=\"/student/classroom/delete-reply\"(?s:.*?)data-confirm-submit(?s:.*?)Delete your reply\\?", mine);
        Assert.Matches($"action=\"/courses/{s.Slug}/review/delete\"", course);
        Assert.Matches("(?s)<button type=\"submit\" form=\"review-delete\" class=\"btn btn--danger\"\\s+data-confirm-submit", course);
        Assert.DoesNotContain("delete-question", theirs, StringComparison.Ordinal);
        Assert.DoesNotContain("delete-reply", theirs, StringComparison.Ordinal);
        Assert.DoesNotContain("review/delete", theirCourse, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AClassmate_PostingTheSameDeletes_IsToldNotFound_AndNothingChanges()
    {
        var s = await SeedAsync();
        using var browser = site.Browser(s.Classmate, AppRoles.Student);

        // A refused form post goes back with the error notice "item not found" (ValidationExceptionFilter), never a success.
        await AssertRefusedAsync(browser, await PostAsync(browser, s, "/student/classroom/delete-reply", new() { ["lectureAnswerId"] = s.ReplyId.ToString() }));
        await AssertRefusedAsync(browser, await PostAsync(browser, s, "/student/classroom/delete-question", new() { ["lectureQuestionId"] = s.QuestionId.ToString() }));
        await AssertRefusedAsync(browser, await PostAsync(browser, s, $"/courses/{s.Slug}/review/delete", new() { ["reviewId"] = s.ReviewId.ToString() }));

        await site.WithDbAsync(async db =>
        {
            Assert.True(await db.CourseReviews.AnyAsync(r => r.Id == s.ReviewId));
            Assert.True(await db.LectureQuestions.AnyAsync(q => q.Id == s.QuestionId));
            Assert.True(await db.LectureAnswers.AnyAsync(a => a.Id == s.ReplyId));
        });
    }

    [Fact]
    public async Task ADeletePostWithoutTheAntiforgeryToken_IsRefused()
    {
        var s = await SeedAsync();
        using var browser = site.Browser(s.Author, AppRoles.Student);


        using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["reviewId"] = s.ReviewId.ToString() });
        var response = await browser.PostAsync($"/courses/{s.Slug}/review/delete", content);

        // GracefulAntiforgeryExceptionFilter answers a missing token by going back; the action never runs.
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        await site.WithDbAsync(async db => Assert.True(await db.CourseReviews.AnyAsync(r => r.Id == s.ReviewId)));
    }
}
