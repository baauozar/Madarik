using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Checkout;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.Infrastructure;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// The admin edits a coupon's expiry date, seat limit and assigned email; the code itself never changes.
/// </summary>
public sealed class AdminEditsACouponTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(TestClock.NowUtc);

    private static AppDbContext NewDb()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"CouponEdit_{Guid.NewGuid():N}").Options);

    private static async Task<CouponCode> SeedAsync(AppDbContext db, int maxUses = 5, int used = 0, string? email = null, DateTime? expires = null)
    {
        var coupon = new CouponCode("MDK-EDIT-EDIT-EDIT", 20, expires ?? TestClock.NowUtc.AddDays(10), email, maxUses);
        db.Coupons.Add(coupon);
        await db.SaveChangesAsync();
        if (used > 0)
        {
            db.Entry(coupon).Property(c => c.UsedCount).CurrentValue = used;
            if (used >= maxUses)
                coupon.Deactivate();   // what checkout does when it takes the last seat
            await db.SaveChangesAsync();
        }
        db.ChangeTracker.Clear();
        return coupon;
    }

    private static UpdateCouponCommandHandler Handler(AppDbContext db) => new(db, TestClock.New());

    private static UpdateCouponCommand Edit(CouponCode coupon, DateOnly? expiresOn = null, int? maxUses = null, string? email = null, byte[]? rowVersion = null)
        => new(coupon.Id, expiresOn ?? DateOnly.FromDateTime(coupon.ExpiresAtUtc), maxUses ?? coupon.MaxUses, email ?? coupon.AssignedEmail, rowVersion);

    // ─────────── Validator ───────────

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(UpdateCouponCommandValidator.MaxDaysAhead, true)]
    [InlineData(UpdateCouponCommandValidator.MaxDaysAhead + 1, false)]
    public void TheExpiryDate_RunsFromTodayUpToTenYears_LikeTheCreateForm(int daysAhead, bool valid)
    {
        var result = new UpdateCouponCommandValidator(TestClock.New())
            .Validate(new UpdateCouponCommand(Guid.CreateVersion7(), Today.AddDays(daysAhead), 5, null, null));

        Assert.Equal(valid, result.IsValid);
        if (!valid)
            Assert.Equal("Val_CouponExpiryRange", Assert.Single(result.Errors).ErrorCode);
    }

    [Fact]
    public void AMissingOrUnreadableDate_IsRefused()
        => Assert.False(new UpdateCouponCommandValidator(TestClock.New())
            .Validate(new UpdateCouponCommand(Guid.CreateVersion7(), default, 5, null, null)).IsValid);

    [Theory]
    [InlineData(0)]
    [InlineData(100_001)]
    public void SeatLimitsOutsideTheCreateRange_AreRefused(int maxUses)
        => Assert.False(new UpdateCouponCommandValidator(TestClock.New())
            .Validate(new UpdateCouponCommand(Guid.CreateVersion7(), Today.AddDays(5), maxUses, null, null)).IsValid);

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("user@")]
    public void AnAssignedEmail_FollowsTheSignUpRule(string email)
        => Assert.False(new UpdateCouponCommandValidator(TestClock.New())
            .Validate(new UpdateCouponCommand(Guid.CreateVersion7(), Today.AddDays(5), 5, email, null)).IsValid);

    [Fact]
    public void AnEmptyAssignedEmail_MeansAnyoneAndIsValid()
        => Assert.True(new UpdateCouponCommandValidator(TestClock.New())
            .Validate(new UpdateCouponCommand(Guid.CreateVersion7(), Today.AddDays(5), 5, "", null)).IsValid);

    // ─────────── Handler rules ───────────

    [Fact]
    public async Task AnEdit_SavesTheExpirySeatsAndEmail_AndKeepsTheCodeAndDiscount()
    {
        await using var db = NewDb();
        var coupon = await SeedAsync(db);

        var code = await Handler(db).Handle(Edit(coupon, Today.AddDays(40), 12, "  vip@academy.test "), default);

        var saved = await db.Coupons.AsNoTracking().SingleAsync();
        Assert.Equal("MDK-EDIT-EDIT-EDIT", code);
        Assert.Equal("MDK-EDIT-EDIT-EDIT", saved.Code);
        Assert.Equal(20, saved.DiscountPercentage);
        Assert.Equal(12, saved.MaxUses);
        Assert.Equal("vip@academy.test", saved.AssignedEmail);   // trimmed the way creation stores it
        Assert.Equal(Today.AddDays(40).ToDateTime(new TimeOnly(23, 59, 59), DateTimeKind.Utc), saved.ExpiresAtUtc);
    }

    [Fact]
    public async Task AnUnchangedDate_KeepsTheStoredExpiryTime()
    {
        await using var db = NewDb();
        var coupon = await SeedAsync(db, expires: TestClock.NowUtc.AddDays(10));

        await Handler(db).Handle(Edit(coupon, maxUses: 9), default);

        Assert.Equal(TestClock.NowUtc.AddDays(10), (await db.Coupons.AsNoTracking().SingleAsync()).ExpiresAtUtc);
    }

    [Fact]
    public async Task TheSeatLimit_CannotDropBelowTheSeatsAlreadyUsed()
    {
        await using var db = NewDb();
        var coupon = await SeedAsync(db, maxUses: 10, used: 4);

        await Assert.ThrowsAsync<BusinessRuleException>(async () => await Handler(db).Handle(Edit(coupon, maxUses: 3), default));

        Assert.Equal(10, (await db.Coupons.AsNoTracking().SingleAsync()).MaxUses);
    }

    [Fact]
    public async Task ASeatLimitEqualToTheSeatsUsed_ClosesTheCode()
    {
        await using var db = NewDb();
        var coupon = await SeedAsync(db, maxUses: 10, used: 4);

        await Handler(db).Handle(Edit(coupon, maxUses: 4), default);

        var saved = await db.Coupons.AsNoTracking().SingleAsync();
        Assert.Equal(4, saved.MaxUses);
        Assert.False(saved.IsActive);
        Assert.False(saved.CanBeRedeemedBy("anyone@academy.test", TestClock.NowUtc));
    }

    [Fact]
    public async Task AddingSeats_ToACodeClosedBecauseItWasUsedUp_OpensItAgain()
    {
        await using var db = NewDb();
        var coupon = await SeedAsync(db, maxUses: 3, used: 3);

        await Handler(db).Handle(Edit(coupon, maxUses: 5), default);

        var saved = await db.Coupons.AsNoTracking().SingleAsync();
        Assert.True(saved.IsActive);
        Assert.True(saved.CanBeRedeemedBy("anyone@academy.test", TestClock.NowUtc));
    }

    [Fact]
    public async Task ACodeTheAdminSwitchedOff_StaysOff_WhenSeatsAreAdded()
    {
        await using var db = NewDb();
        var coupon = await SeedAsync(db, maxUses: 5, used: 1);
        var tracked = await db.Coupons.SingleAsync();
        tracked.Deactivate();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        await Handler(db).Handle(Edit(coupon, maxUses: 50), default);

        Assert.False((await db.Coupons.AsNoTracking().SingleAsync()).IsActive);
    }

    [Theory]
    [InlineData(null, "vip@academy.test")]               // a public code cannot become personal after it was used
    [InlineData("vip@academy.test", "other@academy.test")] // nor move to another person
    [InlineData("vip@academy.test", "")]                   // nor be opened to everyone
    public async Task TheAssignedEmail_CannotChange_OnceTheCodeHasBeenUsed(string? before, string after)
    {
        await using var db = NewDb();
        var coupon = await SeedAsync(db, maxUses: 5, used: 1, email: before);

        await Assert.ThrowsAsync<BusinessRuleException>(async () =>
            await Handler(db).Handle(Edit(coupon, email: after), default));

        Assert.Equal(before, (await db.Coupons.AsNoTracking().SingleAsync()).AssignedEmail);
    }

    [Fact]
    public async Task AUsedCode_KeepingItsEmail_CanStillChangeItsSeatsAndExpiry()
    {
        await using var db = NewDb();
        var coupon = await SeedAsync(db, maxUses: 5, used: 1, email: "vip@academy.test");

        await Handler(db).Handle(Edit(coupon, Today.AddDays(60), 8, "VIP@academy.test"), default);

        var saved = await db.Coupons.AsNoTracking().SingleAsync();
        Assert.Equal(8, saved.MaxUses);
        Assert.True(saved.CanBeRedeemedBy("vip@academy.test", TestClock.NowUtc));
    }

    [Fact]
    public async Task TheAssignedEmail_CanChange_BeforeTheFirstUse()
    {
        await using var db = NewDb();
        var coupon = await SeedAsync(db, email: "old@academy.test");

        await Handler(db).Handle(Edit(coupon, email: ""), default);

        Assert.Null((await db.Coupons.AsNoTracking().SingleAsync()).AssignedEmail);
    }

    [Fact]
    public async Task AnExpiredCode_CanBeGivenAFutureDate_AndWorksAgain()
    {
        await using var db = NewDb();
        var coupon = await SeedAsync(db, expires: TestClock.NowUtc.AddDays(-3));

        await Handler(db).Handle(Edit(coupon, Today.AddDays(7)), default);

        Assert.True((await db.Coupons.AsNoTracking().SingleAsync()).CanBeRedeemedBy("anyone@academy.test", TestClock.NowUtc));
    }

    [Fact]
    public async Task AnExpiredCode_KeepingItsPastDate_IsRefused()
    {
        await using var db = NewDb();
        var coupon = await SeedAsync(db, expires: TestClock.NowUtc.AddHours(-2));   // earlier today: the validator lets the date through

        await Assert.ThrowsAsync<BusinessRuleException>(async () => await Handler(db).Handle(Edit(coupon, maxUses: 9), default));
    }

    [Fact]
    public async Task ADeletedCoupon_IsNotFound_AndStaysDeleted()
    {
        await using var db = NewDb();
        var coupon = await SeedAsync(db);
        (await db.Coupons.SingleAsync()).MarkDeleted();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        await Assert.ThrowsAsync<NotFoundException>(async () => await Handler(db).Handle(Edit(coupon, maxUses: 50), default));

        var gone = await db.Coupons.IgnoreQueryFilters().AsNoTracking().SingleAsync();
        Assert.True(gone.IsDeleted);
        Assert.Equal(5, gone.MaxUses);
    }

    [Fact]
    public async Task AStaleForm_IsRejected_AndAMissingVersionToo()
    {
        await using var db = NewDb();
        var coupon = new CouponCode("MDK-STAL-STAL-STAL", 20, TestClock.NowUtc.AddDays(10), maxUses: 5) { RowVersion = [2, 2, 2, 2, 2, 2, 2, 2] };
        db.Coupons.Add(coupon);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(async () =>
            await Handler(db).Handle(Edit(coupon, maxUses: 9, rowVersion: [1, 1, 1, 1, 1, 1, 1, 1]), default));
        db.ChangeTracker.Clear();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(async () =>
            await Handler(db).Handle(Edit(coupon, maxUses: 9, rowVersion: null), default));

        Assert.Equal(5, (await db.Coupons.AsNoTracking().SingleAsync()).MaxUses);
    }

    // ─────────── On SQLite: the real interceptor, ExecuteUpdate and a checkout racing the edit ───────────

    private static Microsoft.AspNetCore.Http.HttpContextAccessor SignedInAdmin() => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, "admin-id"),
                new Claim(ClaimTypes.Email, "admin@academy.test")
            ], "test"))
        }
    };

    private static async Task<(Guid CourseId, CouponCode Coupon)> SeedCatalogueAsync(AppDbContext db, int maxUses)
    {
        foreach (var id in new[] { "instructor-id", "student-a", "student-b" })
            db.Users.Add(new ApplicationUser { Id = id, UserName = $"{id}@academy.test", Email = $"{id}@academy.test" });
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", "/i.jpg", "instructor-id");
        db.AddRange(category, instructor);
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            100m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
        var coupon = new CouponCode("MDK-RACE-EDIT-SEAT", 50, TestClock.NowUtc.AddDays(30), maxUses: maxUses);
        db.AddRange(course, coupon);
        await db.SaveChangesAsync();
        return (course.Id, coupon);
    }

    private static Task<Guid> CheckoutAsync(AppDbContext db, string student, Guid courseId, string code)
        => new ProcessCourseCheckoutCommandHandler(db, BlankUserDirectory.Instance, TestClock.New(), UnlimitedThrottle.Instance, TestUser.Student(student))
            .Handle(new ProcessCourseCheckoutCommand(student, $"{student}@academy.test", courseId, code), default).AsTask();

    /// <summary>A student's checkout takes a seat after the admin opened the form and before the edit is written.</summary>
    private sealed class CheckoutLandsFirst(SqliteTestDatabase database, Guid courseId, string code) : SaveChangesInterceptor
    {
        private bool _done;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!_done)
            {
                _done = true;
                await using var other = database.NewContext();
                await CheckoutAsync(other, "student-a", courseId, code);
            }

            return result;
        }
    }

    [Fact]
    public async Task ACheckoutBetweenOpeningAndSaving_RefusesTheEdit_AndTheSeatItTookStays()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid courseId; CouponCode opened;
        await using (var db = database.NewContext()) (courseId, _) = await SeedCatalogueAsync(db, maxUses: 5);
        await using (var db = database.NewContext()) opened = await db.Coupons.AsNoTracking().SingleAsync();   // the admin opens the form
        Assert.NotEmpty(opened.RowVersion);

        // Made personal while unused: without the seat-count check this would turn a code another student just used into hers.
        await using (var db = database.NewContext(new CheckoutLandsFirst(database, courseId, opened.Code)))
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(async () => await new UpdateCouponCommandHandler(db, TestClock.New())
                .Handle(new UpdateCouponCommand(opened.Id, Today.AddDays(30), 5, "vip@academy.test", opened.RowVersion), default));

        await using var check = database.NewContext();
        var saved = await check.Coupons.SingleAsync();
        Assert.Equal(1, saved.UsedCount);
        Assert.Null(saved.AssignedEmail);
        Assert.Equal(1, await check.Orders.CountAsync());
    }

    [Fact]
    public async Task AnEditThatClosesTheLastSeat_RefusesTheNextCheckout()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid courseId; CouponCode coupon;
        await using (var db = database.NewContext()) (courseId, coupon) = await SeedCatalogueAsync(db, maxUses: 2);
        await using (var db = database.NewContext()) await CheckoutAsync(db, "student-a", courseId, coupon.Code);

        await using (var db = database.NewContext())
        {
            var opened = await db.Coupons.AsNoTracking().SingleAsync();
            await new UpdateCouponCommandHandler(db, TestClock.New())
                .Handle(new UpdateCouponCommand(opened.Id, DateOnly.FromDateTime(opened.ExpiresAtUtc), 1, null, opened.RowVersion), default);
        }

        await using (var db = database.NewContext())
            await Assert.ThrowsAsync<BusinessRuleException>(() => CheckoutAsync(db, "student-b", courseId, coupon.Code));

        await using var check = database.NewContext();
        var saved = await check.Coupons.SingleAsync();
        Assert.Equal(1, saved.UsedCount);
        Assert.Equal(1, saved.MaxUses);
        Assert.False(await check.Enrollments.AnyAsync(e => e.StudentUserId == "student-b"));
    }

    [Fact]
    public async Task AnEdit_IsWrittenToTheAuditLogByTheInterceptor_InTheAdminsName()
    {
        await using var database = await SqliteTestDatabase.CreateAsync(http: SignedInAdmin());
        CouponCode coupon;
        await using (var db = database.NewContext()) await SeedCatalogueAsync(db, maxUses: 5);
        await using (var db = database.NewContext()) coupon = await db.Coupons.AsNoTracking().SingleAsync();

        await using (var db = database.NewContext())
            await new UpdateCouponCommandHandler(db, TestClock.New())
                .Handle(new UpdateCouponCommand(coupon.Id, DateOnly.FromDateTime(coupon.ExpiresAtUtc), 8, null, coupon.RowVersion), default);

        await using var check = database.NewContext();
        var row = await check.AdminAuditLogs.SingleAsync(l => l.ActionName == "CouponCode.Updated");
        Assert.Contains("MaxUses: 5 → 8", row.Details);
        Assert.Contains("MDK-RACE-EDIT-SEAT", row.Details);
        var saved = await check.Coupons.SingleAsync();
        Assert.Equal("admin@academy.test", saved.LastModifiedBy);
        Assert.Equal(TestClock.NowUtc, saved.LastModifiedAtUtc);
    }
}

/// <summary>The edit form on the admin coupons page, end to end: admin only, antiforgery, the version it was opened with.</summary>
public sealed partial class AdminCouponEditPageTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    private const string Page = "/admin/couponsandoutbox";
    private const string UpdateUrl = "/admin/couponsandoutbox/update-coupon?culture=en";

    [GeneratedRegex("<input[^>]*name=\"codeToken\"[^>]*value=\"([^\"]*)\"")]
    private static partial Regex CodeToken();

    [GeneratedRegex("<input[^>]*id=\"coupon-code\"[^>]*\\svalue=\"([^\"]*)\"")]
    private static partial Regex NewCode();

    private async Task<(HttpClient Admin, Guid CouponId)> AdminWithACouponAsync()
    {
        var admin = site.Browser(await site.CreateUserAsync(), AppRoles.Admin);
        var html = await admin.GetStringAsync(Page);
        var code = WebUtility.HtmlDecode(NewCode().Match(html).Groups[1].Value);
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(html),
            ["code"] = code,
            ["codeToken"] = WebUtility.HtmlDecode(CodeToken().Match(html).Groups[1].Value),
            ["discountPercentage"] = "20",
            ["maxUses"] = "10",
            ["validDays"] = "30"
        });
        using var created = await admin.PostAsync("/admin/couponsandoutbox/create-coupon?culture=en", content);
        var id = Guid.Empty;
        await site.WithDbAsync(async db => id = (await db.Coupons.SingleAsync(c => c.Code == code)).Id);
        return (admin, id);
    }

    private static (string RowVersion, string ExpiresOn) FormOf(string html, Guid couponId)
    {
        var version = Regex.Match(html, $"name=\"couponId\" value=\"{couponId}\" />\\s*<input type=\"hidden\"\\s+name=\"rowVersion\"\\s+value=\"([^\"]*)\"").Groups[1].Value;
        var dateInput = Regex.Match(html, $"<input[^>]*id=\"coupon-exp-{couponId}\"[^>]*>").Value;
        var expires = Regex.Match(dateInput, "\\svalue=\"([^\"]*)\"").Groups[1].Value;
        return (WebUtility.HtmlDecode(version), expires);
    }

    private static FormUrlEncodedContent UpdateForm(string antiforgery, Guid couponId, string rowVersion, string expiresOn, int maxUses, string email) => new(new Dictionary<string, string>
    {
        ["__RequestVerificationToken"] = antiforgery,
        ["couponId"] = couponId.ToString(),
        ["rowVersion"] = rowVersion,
        ["expiresOn"] = expiresOn,
        ["maxUses"] = maxUses.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["assignedEmail"] = email
    });

    private async Task<CouponCode> CouponAsync(Guid id)
    {
        CouponCode? coupon = null;
        await site.WithDbAsync(async db => coupon = await db.Coupons.AsNoTracking().SingleAsync(c => c.Id == id));
        return coupon!;
    }

    [Fact]
    public async Task Admin_SavesTheRowForm_AndTheCodeStaysTheSame()
    {
        var (admin, couponId) = await AdminWithACouponAsync();
        using var _ = admin;
        var before = await CouponAsync(couponId);
        var html = await admin.GetStringAsync(Page);
        var (rowVersion, expiresOn) = FormOf(html, couponId);   // the test site's InMemory rows carry no version, so it is empty here
        Assert.Matches("^\\d{4}-\\d{2}-\\d{2}$", expiresOn);

        using var response = await admin.PostAsync(UpdateUrl, UpdateForm(SignedInSite.AntiforgeryToken(html), couponId, rowVersion, expiresOn, 25, "vip@academy.test"));

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        var after = await CouponAsync(couponId);
        Assert.Equal(before.Code, after.Code);
        Assert.Equal(25, after.MaxUses);
        Assert.Equal("vip@academy.test", after.AssignedEmail);
        Assert.Equal(before.ExpiresAtUtc, after.ExpiresAtUtc);
    }

    [Fact]
    public async Task ARefusedEdit_GoesBackWithANotice_AndChangesNothing()
    {
        var (admin, couponId) = await AdminWithACouponAsync();
        using var _ = admin;
        var html = await admin.GetStringAsync(Page);
        var (rowVersion, expiresOn) = FormOf(html, couponId);
        using var request = new HttpRequestMessage(HttpMethod.Post, UpdateUrl)
        {
            Content = UpdateForm(SignedInSite.AntiforgeryToken(html), couponId, rowVersion, expiresOn, 0, "")
        };
        request.Headers.Referrer = new Uri(admin.BaseAddress!, Page + "?culture=en");

        using var response = await admin.SendAsync(request);

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal(10, (await CouponAsync(couponId)).MaxUses);
    }

    [Fact]
    public async Task Student_CannotEditACoupon()
    {
        var (admin, couponId) = await AdminWithACouponAsync();
        admin.Dispose();
        using var student = site.Browser(await site.CreateUserAsync(), AppRoles.Student);

        using var response = await student.PostAsync(UpdateUrl, UpdateForm("", couponId, "", "2030-01-01", 99, "student@academy.test"));

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Contains("/error/403", response.Headers.Location?.ToString(), StringComparison.OrdinalIgnoreCase);
        var coupon = await CouponAsync(couponId);
        Assert.Equal(10, coupon.MaxUses);
        Assert.Null(coupon.AssignedEmail);
    }
}
