using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Admin;
using Madarik.Domain.Common;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Exceptions;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Security;
using Madarik.IntegrationTests.Infrastructure;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI;
using Madarik.WebUI.Areas.Admin.Controllers;
using Madarik.WebUI.Controllers;
using Mediator;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

public sealed class CouponCodeGenerationTests
{
    private sealed class NoopLogger : IActivityLogger
    {
        public Task LogAsync(string action, string targetEntity, string targetId, string details, CancellationToken ct = default, string? actorUserId = null, string? actorEmail = null)
            => Task.CompletedTask;
        public Task StageAsync(string action, string targetEntity, string targetId, string details, CancellationToken ct = default, string? actorUserId = null, string? actorEmail = null)
            => Task.CompletedTask;
    }

    private static AppDbContext NewDb()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"CouponGen_{Guid.NewGuid():N}").Options);

    private static CouponCodeSigner NewSigner(TimeProvider clock) => new(new EphemeralDataProtectionProvider(), clock);

    [Fact]
    public void GeneratedCodes_HaveTheMdkFormat_AndUseOnlyTheCrockfordAlphabet()
    {
        for (var i = 0; i < 2000; i++)
        {
            var code = CouponCodeGenerator.Generate();

            Assert.Matches("^MDK-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}$", code);
            Assert.Equal(code, code.ToUpperInvariant());
        }
    }

    [Fact]
    public void GeneratedCodes_DoNotRepeat_OverManySamples()
    {
        var codes = Enumerable.Range(0, 20_000).Select(_ => CouponCodeGenerator.Generate()).ToHashSet();

        Assert.Equal(20_000, codes.Count);
    }

    [Fact]
    public void AGeneratedAndSignedCode_PassesTheCouponValidator()
    {
        var clock = TestClock.New();
        var signer = NewSigner(clock);
        var admin = TestUser.Admin();
        var validator = new CreateCouponCommandValidator(clock, signer, admin);
        var code = CouponCodeGenerator.Generate();
        var command = new CreateCouponCommand(code, signer.Sign(code, admin.UserId!), 10, 5, clock.GetUtcNow().UtcDateTime.AddDays(30));

        Assert.True(validator.Validate(command).IsValid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("forged-token")]
    public void AHandCraftedWellFormedCode_WithoutAValidToken_IsRefusedWithTheGeneratedOnlyMessage(string? token)
    {
        var clock = TestClock.New();
        var validator = new CreateCouponCommandValidator(clock, NewSigner(clock), TestUser.Admin());
        var command = new CreateCouponCommand("MDK-AAAA-BBBB-CCCC", token, 10, 5, clock.GetUtcNow().UtcDateTime.AddDays(30));

        var result = validator.Validate(command);

        var error = Assert.Single(result.Errors);
        Assert.Equal("Val_CouponCodeNotGenerated", error.ErrorCode);
        Assert.Equal(nameof(CreateCouponCommand.Code), error.PropertyName);
    }

    [Fact]
    public async Task TheQuery_ReturnsAFreshSignedCode_ForTheCurrentAdmin_AndStoresNothing()
    {
        await using var db = NewDb();
        db.Coupons.Add(new CouponCode("MDK-AAAA-AAAA-AAAA", 10, TestClock.New().GetUtcNow().UtcDateTime.AddDays(5)));
        await db.SaveChangesAsync();
        var signer = NewSigner(TestClock.New());

        var generated = await new GenerateCouponCodeQueryHandler(db, signer, TestUser.Admin("admin-a"))
            .Handle(new GenerateCouponCodeQuery(), default);

        Assert.NotEqual("MDK-AAAA-AAAA-AAAA", generated.Code);
        Assert.True(signer.IsValid(generated.Code, generated.Token, "admin-a"));
        Assert.False(signer.IsValid(generated.Code, generated.Token, "admin-b"));
        Assert.Equal(1, await db.Coupons.IgnoreQueryFilters().CountAsync());
    }

    [Fact]
    public async Task TheQuery_WithNoSignedInUser_IsRefused_AndMakesNoToken()
    {
        await using var db = NewDb();
        var handler = new GenerateCouponCodeQueryHandler(db, NewSigner(TestClock.New()), new TestUser("", AppRoles.Admin));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
            await handler.Handle(new GenerateCouponCodeQuery(), default));
    }

    private sealed class CompetingCouponFirst(SqliteTestDatabase database, string code) : SaveChangesInterceptor
    {
        private bool _done;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!_done)
            {
                _done = true;
                await using var other = database.NewContext();
                other.Coupons.Add(new CouponCode(code, 10, database.Clock.GetUtcNow().UtcDateTime.AddDays(5)));
                await other.SaveChangesAsync(cancellationToken);
            }

            return result;
        }
    }

    [Fact]
    public async Task ASignedCode_PostedTwiceInParallel_IsSavedOnce_AndTheLoserGetsTheDuplicateNotice()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        const string code = "MDK-RACE-RACE-RACE";
        var expires = database.Clock.GetUtcNow().UtcDateTime.AddDays(30);

        // The other post saves between this post's duplicate check and its insert; SQLite enforces the same unique index
        await using (var db = database.NewContext(new CompetingCouponFirst(database, code)))
        {
            var refused = await Assert.ThrowsAsync<BusinessRuleException>(async () =>
                await new CreateCouponCommandHandler(db, new NoopLogger())
                    .Handle(new CreateCouponCommand(code, null, 10, 5, expires), default));
            Assert.Contains(code, refused.Message);
        }

        await using var check = database.NewContext();
        Assert.Equal(1, await check.Coupons.IgnoreQueryFilters().CountAsync(c => c.Code == code));
    }

    [Fact]
    public async Task CreateCoupon_DuplicateCode_IsRefused_EvenWhenTheFirstOneIsSoftDeleted()
    {
        await using var db = NewDb();
        var live = new CouponCode("MDK-LIVE-LIVE-LIVE", 10, TestClock.New().GetUtcNow().UtcDateTime.AddDays(5));
        var gone = new CouponCode("MDK-GONE-GONE-GONE", 10, TestClock.New().GetUtcNow().UtcDateTime.AddDays(5));
        db.Coupons.AddRange(live, gone);
        await db.SaveChangesAsync();
        gone.MarkDeleted();
        await db.SaveChangesAsync();
        var handler = new CreateCouponCommandHandler(db, new NoopLogger());
        var expires = TestClock.New().GetUtcNow().UtcDateTime.AddDays(30);

        await Assert.ThrowsAsync<BusinessRuleException>(async () =>
            await handler.Handle(new CreateCouponCommand("mdk-live-live-live", null, 10, 5, expires), default));
        await Assert.ThrowsAsync<BusinessRuleException>(async () =>
            await handler.Handle(new CreateCouponCommand("MDK-GONE-GONE-GONE", null, 10, 5, expires), default));
    }
}

public sealed class CouponCodeSignerTests
{
    private const string Code = "MDK-7K3P-Q9ZX-4M2D";
    private readonly FakeTimeProvider _clock = TestClock.New();
    private readonly EphemeralDataProtectionProvider _keys = new();
    private readonly CouponCodeSigner _signer;

    public CouponCodeSignerTests() => _signer = new CouponCodeSigner(_keys, _clock);

    [Fact]
    public void ASignedCode_IsAccepted_ForTheAdminItWasMadeFor_InAnyLetterCase()
    {
        var token = _signer.Sign(Code, "admin-a");

        Assert.True(_signer.IsValid(Code, token, "admin-a"));
        Assert.True(_signer.IsValid(" " + Code.ToLowerInvariant() + " ", token, "admin-a"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void AnUnsignedCode_IsRefused(string? token)
        => Assert.False(_signer.IsValid(Code, token, "admin-a"));

    [Fact]
    public void AForgedOrTamperedToken_IsRefused()
    {
        var token = _signer.Sign(Code, "admin-a");
        var tampered = token[..^2] + (token[^2] == 'A' ? 'B' : 'A') + token[^1];

        Assert.False(_signer.IsValid(Code, "CfDJ8-not-a-real-token", "admin-a"));
        Assert.False(_signer.IsValid(Code, tampered, "admin-a"));
    }

    private sealed class CountingProtectionProvider : IDataProtectionProvider, IDataProtector
    {
        public int Unprotects { get; private set; }
        public IDataProtector CreateProtector(string purpose) => this;
        public byte[] Protect(byte[] plaintext) => plaintext;
        public byte[] Unprotect(byte[] protectedData)
        {
            Unprotects++;
            return protectedData;
        }
    }

    [Fact]
    public void AnOversizedToken_IsRefusedWithoutDecrypting()
    {
        var counting = new CountingProtectionProvider();
        var signer = new CouponCodeSigner(counting, _clock);

        Assert.False(signer.IsValid(Code, new string('A', CouponCodeSigner.MaxTokenLength + 1), "admin-a"));
        Assert.Equal(0, counting.Unprotects);

        // The same call with a short token does reach the protector, so the counter really watches it
        Assert.False(signer.IsValid(Code, "AAAA", "admin-a"));
        Assert.Equal(1, counting.Unprotects);
    }

    [Fact]
    public void ATokenFromAnotherKeyRing_IsRefused()
    {
        var foreign = new CouponCodeSigner(new EphemeralDataProtectionProvider(), _clock).Sign(Code, "admin-a");

        Assert.False(_signer.IsValid(Code, foreign, "admin-a"));
    }

    [Fact]
    public void AnExpiredToken_IsRefused()
    {
        var token = _signer.Sign(Code, "admin-a");

        _clock.Advance(CouponCodeSigner.Lifetime);
        Assert.True(_signer.IsValid(Code, token, "admin-a"));

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False(_signer.IsValid(Code, token, "admin-a"));
    }

    [Fact]
    public void ATokenIssuedInTheFuture_BeyondTheClockSkew_IsRefused()
    {
        var aheadClock = new FakeTimeProvider(TestClock.Start.AddHours(1));
        var token = new CouponCodeSigner(_keys, aheadClock).Sign(Code, "admin-a");

        Assert.False(_signer.IsValid(Code, token, "admin-a"));
    }

    [Fact]
    public void AnotherAdminsToken_IsRefused()
    {
        var token = _signer.Sign(Code, "admin-a");

        Assert.False(_signer.IsValid(Code, token, "admin-b"));
        Assert.False(_signer.IsValid(Code, token, null));
    }

    [Fact]
    public void ATokenMadeForAnotherCode_IsRefused()
    {
        var token = _signer.Sign(Code, "admin-a");

        Assert.False(_signer.IsValid("MDK-AAAA-BBBB-CCCC", token, "admin-a"));
    }
}

public sealed class CouponPageSurvivesAFailedSuggestionTests
{
    private sealed class MemoryTempData : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private sealed class KeyEcho : IStringLocalizer<SharedResource>
    {
        public LocalizedString this[string name] => new(name, name);
        public LocalizedString this[string name, params object[] arguments] => new(name, name);
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }

    [Fact]
    public async Task WhenNoFreeCodeIsFound_TheCouponAndOutboxPageStillRenders_WithAnEmptyFormAndANotice()
    {
        var coupons = new List<CouponAdminItemDto>();
        var sent = new List<object>();
        var sender = RecordingProxy<ISender>.Create(sent, message => message switch
        {
            GenerateCouponCodeQuery => throw new BusinessRuleException("Could not generate a free coupon code. Try again.", "x"),
            GetAdminCouponsQuery => (IReadOnlyList<CouponAdminItemDto>)coupons,
            GetAdminOutboxMonitorQuery => (IReadOnlyList<OutboxAdminItemDto>)new List<OutboxAdminItemDto>(),
            _ => null
        });
        var http = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton<IStringLocalizer<SharedResource>>(new KeyEcho()).BuildServiceProvider()
        };
        var controller = new CouponsAndOutboxController(sender, TestClock.New())
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new TempDataDictionary(http, new MemoryTempData())
        };

        var result = await controller.Index(default);

        var model = Assert.IsType<AdminCouponsAndOutboxPageViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal("", model.NewCode.Code);
        Assert.Equal("", model.NewCode.Token);
        Assert.Same(coupons, model.Coupons);
        Assert.Equal("AdminCouponsAndOutboxIndex_GenerateCodeFailed", controller.TempData[MadarikControllerBase.NoticeKey]);
        Assert.Equal("warning", controller.TempData[MadarikControllerBase.ToastTypeKey]);
    }
}

public sealed class CouponCodeEndpointTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    private const string Url = "/admin/couponsandoutbox/generate-code";
    private const string Page = "/admin/couponsandoutbox";
    private const string CreateUrl = "/admin/couponsandoutbox/create-coupon?culture=en";

    // The generate button's fetch asks for JSON, so the site answers it as an API call
    private static HttpRequestMessage FetchRequest()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Url);
        request.Headers.Add("Accept", "application/json");
        return request;
    }

    private async Task<(HttpClient Admin, string Token)> AdminWithTokenAsync()
    {
        var admin = site.Browser(await site.CreateUserAsync(), AppRoles.Admin);
        var token = SignedInSite.AntiforgeryToken(await admin.GetStringAsync(Page));
        return (admin, token);
    }

    private static string CodeInput(string html) => Regex.Match(html, "<input[^>]*id=\"coupon-code\"[^>]*>").Value;

    private static (string Code, string Token) FormCode(string html)
    {
        var code = Regex.Match(CodeInput(html), "\\svalue=\"([^\"]*)\"").Groups[1].Value;
        var token = Regex.Match(html, "<input[^>]*name=\"codeToken\"[^>]*value=\"([^\"]*)\"").Groups[1].Value;
        return (WebUtility.HtmlDecode(code), WebUtility.HtmlDecode(token));
    }

    private static FormUrlEncodedContent CreateForm(string antiforgery, string code, string? codeToken) => new(new Dictionary<string, string>
    {
        ["__RequestVerificationToken"] = antiforgery,
        ["code"] = code,
        ["codeToken"] = codeToken ?? "",
        ["discountPercentage"] = "20",
        ["maxUses"] = "10",
        ["validDays"] = "30"
    });

    private async Task<bool> CouponExistsAsync(string code)
    {
        var exists = false;
        await site.WithDbAsync(async db => exists = await db.Coupons.IgnoreQueryFilters().AnyAsync(c => c.Code == code));
        return exists;
    }

    private async Task<int> CouponCountAsync(string code)
    {
        var count = 0;
        await site.WithDbAsync(async db => count = await db.Coupons.IgnoreQueryFilters().CountAsync(c => c.Code == code));
        return count;
    }

    [Fact]
    public async Task Admin_WithTheToken_GetsAJsonCodeAndItsSignedToken()
    {
        var (admin, token) = await AdminWithTokenAsync();
        using var _ = admin;
        using var request = new HttpRequestMessage(HttpMethod.Post, Url);
        request.Headers.Add("RequestVerificationToken", token);
        request.Headers.Add("Accept", "application/json");

        using var response = await admin.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Matches("^MDK-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}$", json.RootElement.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("token").GetString()));
    }

    [Fact]
    public async Task TheCouponFormCodeInput_IsReadOnly_SoItStillPosts()
    {
        var (admin, _) = await AdminWithTokenAsync();
        using var _ = admin;

        var html = await admin.GetStringAsync(Page);

        var input = CodeInput(html);
        Assert.Matches(@"\sreadonly(\s|=|/|>)", input);
        Assert.DoesNotContain("disabled", input);
        Assert.Contains("name=\"code\"", input);
    }

    [Fact]
    public async Task WithoutJavaScript_TheCreateForm_ArrivesWithAServerMadeCodeAndItsToken()
    {
        var (admin, _) = await AdminWithTokenAsync();
        using var _ = admin;

        var (code, codeToken) = FormCode(await admin.GetStringAsync(Page));

        Assert.Matches("^MDK-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}$", code);
        Assert.False(string.IsNullOrWhiteSpace(codeToken));
    }

    [Fact]
    public async Task ThePageCodeWithItsToken_IsSaved()
    {
        var (admin, antiforgery) = await AdminWithTokenAsync();
        using var _ = admin;
        var (code, codeToken) = FormCode(await admin.GetStringAsync(Page));

        using var response = await admin.PostAsync(CreateUrl, CreateForm(antiforgery, code, codeToken));

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.True(await CouponExistsAsync(code));
    }

    [Fact]
    public async Task AHandCraftedWellFormedCode_WithoutAToken_IsRefusedWithAClearMessage()
    {
        var (admin, antiforgery) = await AdminWithTokenAsync();
        using var _ = admin;
        var crafted = CouponCodeGenerator.Generate();
        using var request = new HttpRequestMessage(HttpMethod.Post, CreateUrl) { Content = CreateForm(antiforgery, crafted, null) };
        request.Headers.Referrer = new Uri(admin.BaseAddress!, Page + "?culture=en");

        using var response = await admin.SendAsync(request);

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.False(await CouponExistsAsync(crafted));
        var back = await admin.GetStringAsync(response.Headers.Location!);
        Assert.Contains("This code was not made by the site for you", WebUtility.HtmlDecode(back));
    }

    [Fact]
    public async Task ATokenFromThePage_DoesNotCoverADifferentCode()
    {
        var (admin, antiforgery) = await AdminWithTokenAsync();
        using var _ = admin;
        var (_, codeToken) = FormCode(await admin.GetStringAsync(Page));
        var crafted = CouponCodeGenerator.Generate();

        using var response = await admin.PostAsync(CreateUrl, CreateForm(antiforgery, crafted, codeToken));

        Assert.False(await CouponExistsAsync(crafted));
    }

    [Fact]
    public async Task AnotherAdminsCodeAndToken_AreRefused()
    {
        var (adminA, _) = await AdminWithTokenAsync();
        using var a = adminA;
        var (code, codeToken) = FormCode(await adminA.GetStringAsync(Page));
        var (adminB, antiforgeryB) = await AdminWithTokenAsync();
        using var b = adminB;

        using var response = await adminB.PostAsync(CreateUrl, CreateForm(antiforgeryB, code, codeToken));

        Assert.False(await CouponExistsAsync(code));
    }

    [Fact]
    public async Task ASignedCode_PostedTwice_IsSavedOnce()
    {
        var (admin, antiforgery) = await AdminWithTokenAsync();
        using var _ = admin;
        var (code, codeToken) = FormCode(await admin.GetStringAsync(Page));

        using var first = await admin.PostAsync(CreateUrl, CreateForm(antiforgery, code, codeToken));
        using var second = await admin.PostAsync(CreateUrl, CreateForm(antiforgery, code, codeToken));

        Assert.Equal(1, await CouponCountAsync(code));
    }

    [Fact]
    public async Task Admin_WithoutTheToken_IsRedirectedWithNoCode()
    {
        var (admin, _) = await AdminWithTokenAsync();
        using var _ = admin;

        using var response = await admin.SendAsync(FetchRequest());

        // GracefulAntiforgeryExceptionFilter sends a failed token back with a notice (302), and no code is produced
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.DoesNotContain("MDK-", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Student_IsForbidden()
    {
        using var student = site.Browser(await site.CreateUserAsync(), AppRoles.Student);

        using var response = await student.SendAsync(FetchRequest());

        // The cookie scheme answers a fetch with a redirect to /error/403, never with a code
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Contains("/error/403", response.Headers.Location?.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MDK-", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Anonymous_IsRefused()
    {
        using var visitor = site.Visitor();

        using var response = await visitor.SendAsync(FetchRequest());

        Assert.True(response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
            $"anonymous got {(int)response.StatusCode}");
    }
}
