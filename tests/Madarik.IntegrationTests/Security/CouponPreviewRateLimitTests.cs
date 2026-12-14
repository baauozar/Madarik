using System.Net;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// SEC-02: the checkout page says whether a typed coupon is valid, so it had only the global ceiling (600 a minute) between
/// an account and guessing codes. The coupon budget counts requests that carry couponCode, per account; SEC-11 made the
/// payment draw on the same budget.
/// </summary>
public sealed class CouponPreviewRateLimitTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    private async Task<Guid> SeedPaidCourseAsync()
    {
        var instructorUser = await site.CreateUserAsync();
        var tag = Guid.NewGuid().ToString("N")[..8];
        var courseId = Guid.Empty;
        await site.WithDbAsync(async db =>
        {
            var category = new Category("Eng " + tag, "هندسة " + tag, "eng-" + tag);
            var profile = new InstructorProfile("Lina", "لينا", "Engineer", "مهندسة", "Summary", "ملخص", "Bio", "نبذة", null, instructorUser);
            db.AddRange(category, profile);
            await db.SaveChangesAsync();
            var paid = new Course("Paid " + tag, "مدفوعة " + tag, "paid-" + tag, "Valid description here.", "وصف صالح هنا.", 30m, "/t.jpg",
                "https://player.vimeo.com/video/67957799", category.Id, profile.Id, status: CourseStatus.Published);
            db.Add(paid);
            await db.SaveChangesAsync();
            courseId = paid.Id;
        });
        return courseId;
    }

    [Fact]
    public async Task CouponPreview_IsRateLimitedPerUser()
    {
        var courseId = await SeedPaidCourseAsync();
        using var guesser = site.Browser(await site.CreateUserAsync(), AppRoles.Student);
        using var someoneElse = site.Browser(await site.CreateUserAsync(), AppRoles.Student);

        for (var attempt = 0; attempt < 10; attempt++)
        {
            using var allowed = await guesser.GetAsync($"/checkout/{courseId}?couponCode=GUESS{attempt}");
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        using var refused = await guesser.GetAsync($"/checkout/{courseId}?couponCode=GUESS10");
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);

        // The page itself (no code typed) and another account are not counted against this one.
        using var plainPage = await guesser.GetAsync($"/checkout/{courseId}");
        Assert.Equal(HttpStatusCode.OK, plainPage.StatusCode);
        using var other = await someoneElse.GetAsync($"/checkout/{courseId}?couponCode=GUESS0");
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
    }

    private static async Task<HttpResponseMessage> PayAsync(HttpClient browser, Guid courseId, string token, string couponCode)
        => await browser.PostAsync("/checkout/pay", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["courseId"] = courseId.ToString(),
            ["couponCode"] = couponCode
        }));

    /// <summary>
    /// SEC-11: a payment with a code also tells whether the code is valid (a refused code fails it), so it draws on the
    /// preview's budget: five previews and five payments use it up, and both the next payment and the next preview are refused.
    /// </summary>
    [Fact]
    public async Task PayWithCoupon_CountsTowardCouponPreviewLimit()
    {
        var courseId = await SeedPaidCourseAsync();
        using var guesser = site.Browser(await site.CreateUserAsync(), AppRoles.Student);
        var token = SignedInSite.AntiforgeryToken(await guesser.GetStringAsync($"/checkout/{courseId}"));

        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var preview = await guesser.GetAsync($"/checkout/{courseId}?couponCode=GUESS{attempt}");
            Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
            using var pay = await PayAsync(guesser, courseId, token, $"PAY{attempt}");
            Assert.NotEqual(HttpStatusCode.SeeOther, pay.StatusCode);
            Assert.NotEqual(HttpStatusCode.TooManyRequests, pay.StatusCode);
        }

        // A browser form goes back with the rate-limit notice (303), as the middleware's limits answer.
        using var refusedPay = await PayAsync(guesser, courseId, token, "PAY5");
        Assert.Equal(HttpStatusCode.SeeOther, refusedPay.StatusCode);
        Assert.NotNull(refusedPay.Headers.RetryAfter);
        using var refusedPreview = await guesser.GetAsync($"/checkout/{courseId}?couponCode=GUESS5");
        Assert.Equal(HttpStatusCode.TooManyRequests, refusedPreview.StatusCode);

        // Nothing was bought with the refused attempts.
        await site.WithDbAsync(async db => Assert.False(await db.Enrollments.AnyAsync(e => e.CourseId == courseId)));
    }

    [Fact]
    public async Task AnotherAccount_HasItsOwnCouponBudget()
    {
        var courseId = await SeedPaidCourseAsync();
        using var guesser = site.Browser(await site.CreateUserAsync(), AppRoles.Student);
        using var someoneElse = site.Browser(await site.CreateUserAsync(), AppRoles.Student);
        var token = SignedInSite.AntiforgeryToken(await guesser.GetStringAsync($"/checkout/{courseId}"));
        for (var attempt = 0; attempt < 10; attempt++)
            (await PayAsync(guesser, courseId, token, $"PAY{attempt}")).Dispose();
        using (var refused = await guesser.GetAsync($"/checkout/{courseId}?couponCode=GUESS"))
            Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);

        for (var attempt = 0; attempt < 10; attempt++)
        {
            using var allowed = await someoneElse.GetAsync($"/checkout/{courseId}?couponCode=GUESS{attempt}");
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }
    }
}
