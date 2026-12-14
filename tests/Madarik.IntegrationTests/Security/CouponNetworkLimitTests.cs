using System.Net;
using System.Security.Claims;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// SEC-20: the coupon budget was per account only, so accounts opened from one network (20 sign-ups an hour each) multiplied
/// the guesses. A second budget per network caps them together.
/// </summary>
public sealed class CouponNetworkLimitTests(CouponNetworkLimitTests.NetworkLimitedSite site) : IClassFixture<CouponNetworkLimitTests.NetworkLimitedSite>
{
    private const int NetworkPerMinute = 5;

    public sealed class NetworkLimitedSite : SignedInSite
    {
        protected override void ConfigureSettings(IWebHostBuilder builder)
            => builder.UseSetting("RateLimiting:CouponNetworkPerMinute", NetworkPerMinute.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task CouponAttempts_FromManyAccountsOnOneNetwork_AreCapped()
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

        // Each account makes one attempt, well inside its own 10 a minute: only the shared network budget can refuse.
        for (var account = 0; account < NetworkPerMinute; account++)
        {
            using var browser = site.Browser(await site.CreateUserAsync(), AppRoles.Student);
            using var allowed = await browser.GetAsync($"/checkout/{courseId}?couponCode=GUESS{account}");
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        using var another = site.Browser(await site.CreateUserAsync(), AppRoles.Student);
        using var refused = await another.GetAsync($"/checkout/{courseId}?couponCode=GUESS");
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);

        // The page without a code is not counted.
        using var plain = await another.GetAsync($"/checkout/{courseId}");
        Assert.Equal(HttpStatusCode.OK, plain.StatusCode);
    }

    private static DefaultHttpContext From(string network, string userId) => new()
    {
        Connection = { RemoteIpAddress = IPAddress.Parse(network) },
        User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId)], "test"))
    };

    [Fact]
    public void AnAccountThatIsOutOfAttempts_DoesNotUseTheNetworksBudget()
    {
        using var limiter = new CouponAttemptLimiter(permitLimit: 2, networkPermitLimit: 4);
        var guesser = From("203.0.113.7", "guesser");

        Assert.True(limiter.Acquire(guesser).IsAcquired);
        Assert.True(limiter.Acquire(guesser).IsAcquired);
        for (var refused = 0; refused < 10; refused++)
            Assert.False(limiter.Acquire(guesser).IsAcquired);

        // Two network permits are left for the neighbours, then the network is refused for everyone on it.
        var neighbour = From("203.0.113.7", "neighbour");
        Assert.True(limiter.Acquire(neighbour).IsAcquired);
        Assert.True(limiter.Acquire(neighbour).IsAcquired);
        Assert.False(limiter.Acquire(From("203.0.113.7", "third")).IsAcquired);

        // Another network is untouched.
        Assert.True(limiter.Acquire(From("198.51.100.9", "elsewhere")).IsAcquired);
    }

    [Fact]
    public void AccountsOnOneIPv6Network_ShareTheBudget()
    {
        using var limiter = new CouponAttemptLimiter(permitLimit: 10, networkPermitLimit: 2);

        Assert.True(limiter.Acquire(From("2001:db8:1:2::1", "a")).IsAcquired);
        Assert.True(limiter.Acquire(From("2001:db8:1:2:ffff::2", "b")).IsAcquired);
        Assert.False(limiter.Acquire(From("2001:db8:1:2:abcd::3", "c")).IsAcquired);
    }
}
